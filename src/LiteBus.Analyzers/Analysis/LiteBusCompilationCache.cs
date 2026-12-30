using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Shares per-compilation symbol resolution, transitive assembly filtering, and lazy compilation-end indexes
///     across all LiteBus analyzers for the lifetime of a <see cref="Compilation" />.
/// </summary>
/// <remarks>
///     Keyed through <see cref="ConditionalWeakTable{TKey, TValue}" />, so entries are collected as soon as Roslyn
///     discards an older compilation snapshot. Referenced-assembly indexes are built lazily and must be queried only
///     from compilation-end actions so per-file IDE analysis pays zero referenced-assembly scan cost.
/// </remarks>
internal sealed class LiteBusCompilationCache
{
    private static readonly ConditionalWeakTable<Compilation, LiteBusCompilationCache> Cache = new();

    private readonly Lazy<LiteBusKnownSymbols> _symbols;

    private readonly ConcurrentDictionary<string, INamedTypeSymbol?> _adHocTypes = new(StringComparer.Ordinal);

    private readonly object _indexGate = new();

    private Dictionary<SyntaxTree, int>? _syntaxTreeOrder;

    private ImmutableArray<IAssemblySymbol> _liteBusReferencingAssemblies;

    private bool _hasLiteBusReferencingAssemblies;

    private ImmutableArray<IAssemblySymbol> _declaringAttributeAssemblies;

    private bool _hasDeclaringAttributeAssemblies;

    private ReferencedAssemblyIndex? _referencedAssemblyIndex;

    private ImmutableDictionary<INamedTypeSymbol, ImmutableHashSet<INamedTypeSymbol>>? _declaringAttributesByValueType;

    private int _referencedAssemblyWalkCount;

    private int _declaringAttributeWalkCount;

    private int _scannedReferencedAssemblyCount;

    private LiteBusCompilationCache(Compilation compilation)
    {
        Compilation = compilation;
        _symbols = new Lazy<LiteBusKnownSymbols>(
            () => new LiteBusKnownSymbols(Compilation),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    internal static LiteBusCompilationCache Get(Compilation compilation)
    {
        if (compilation is null)
        {
            throw new ArgumentNullException(nameof(compilation));
        }

        return Cache.GetValue(compilation, static target => new LiteBusCompilationCache(target));
    }

    internal Compilation Compilation { get; }

    internal LiteBusKnownSymbols Symbols => _symbols.Value;

    internal int ReferencedAssemblyWalkCount => Volatile.Read(ref _referencedAssemblyWalkCount);

    internal int DeclaringAttributeWalkCount => Volatile.Read(ref _declaringAttributeWalkCount);

    internal int ScannedReferencedAssemblyCount => Volatile.Read(ref _scannedReferencedAssemblyCount);

    internal INamedTypeSymbol? GetTypeByMetadataName(string metadataName)
    {
        if (_adHocTypes.TryGetValue(metadataName, out var cached))
        {
            return cached;
        }

        var resolved = Compilation.GetTypeByMetadataName(metadataName);
        return _adHocTypes.GetOrAdd(metadataName, resolved);
    }

    internal Dictionary<SyntaxTree, int> GetSyntaxTreeOrder()
    {
        var existing = Volatile.Read(ref _syntaxTreeOrder);

        if (existing is not null)
        {
            return existing;
        }

        var order = new Dictionary<SyntaxTree, int>();
        var index = 0;

        foreach (var tree in Compilation.SyntaxTrees)
        {
            order[tree] = index;
            index++;
        }

        Interlocked.CompareExchange(ref _syntaxTreeOrder, order, null);
        return Volatile.Read(ref _syntaxTreeOrder)!;
    }

    internal ImmutableArray<IAssemblySymbol> GetLiteBusReferencingAssemblies(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _hasLiteBusReferencingAssemblies))
        {
            return _liteBusReferencingAssemblies;
        }

        lock (_indexGate)
        {
            if (_hasLiteBusReferencingAssemblies)
            {
                return _liteBusReferencingAssemblies;
            }

            _liteBusReferencingAssemblies = ComputeReachableAssemblies(
                includeLiteBusAssemblies: false,
                targetRootAssembly: null,
                cancellationToken);
            Volatile.Write(ref _hasLiteBusReferencingAssemblies, true);
            return _liteBusReferencingAssemblies;
        }
    }

    internal ImmutableArray<IAssemblySymbol> GetDeclaringAttributeAssemblies(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _hasDeclaringAttributeAssemblies))
        {
            return _declaringAttributeAssemblies;
        }

        lock (_indexGate)
        {
            if (_hasDeclaringAttributeAssemblies)
            {
                return _declaringAttributeAssemblies;
            }

            var annotationAssembly = Symbols.Declarations.MessageDeclarationAnnotation?.ContainingAssembly;

            _declaringAttributeAssemblies = annotationAssembly is null
                ? ImmutableArray<IAssemblySymbol>.Empty
                : ComputeReachableAssemblies(
                    includeLiteBusAssemblies: true,
                    targetRootAssembly: annotationAssembly,
                    cancellationToken);
            Volatile.Write(ref _hasDeclaringAttributeAssemblies, true);
            return _declaringAttributeAssemblies;
        }
    }

    internal ReferencedAssemblyIndex GetReferencedAssemblyIndex(CancellationToken cancellationToken = default)
    {
        var existing = Volatile.Read(ref _referencedAssemblyIndex);

        if (existing is not null)
        {
            return existing;
        }

        lock (_indexGate)
        {
            if (_referencedAssemblyIndex is not null)
            {
                return _referencedAssemblyIndex;
            }

            var eligible = GetLiteBusReferencingAssemblies(cancellationToken);
            var index = ReferencedAssemblyIndex.Build(Compilation, Symbols, eligible, cancellationToken);
            Interlocked.Increment(ref _referencedAssemblyWalkCount);
            Volatile.Write(ref _scannedReferencedAssemblyCount, index.ScannedAssemblyCount);
            Volatile.Write(ref _referencedAssemblyIndex, index);
            return index;
        }
    }

    /// <summary>
    ///     Gets all referenced attribute classes annotated with <c>[MessageDeclaration(typeof(TValue))]</c>, indexed
    ///     by their declared value type.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>An immutable map from value type symbol to declaring attribute symbols.</returns>
    /// <remarks>
    ///     Walks only assemblies that reference the <c>[MessageDeclaration]</c> assembly directly or transitively, and
    ///     inspects custom attributes only on classes deriving from <c>System.Attribute</c>, avoiding the entire .NET
    ///     BCL and unrelated third-party NuGet packages.
    /// </remarks>
    internal ImmutableDictionary<INamedTypeSymbol, ImmutableHashSet<INamedTypeSymbol>> GetDeclaringAttributesByValueType(
        CancellationToken cancellationToken = default)
    {
        var existing = Volatile.Read(ref _declaringAttributesByValueType);

        if (existing is not null)
        {
            return existing;
        }

        lock (_indexGate)
        {
            if (_declaringAttributesByValueType is not null)
            {
                return _declaringAttributesByValueType;
            }

            var symbols = Symbols;
            var annotation = symbols.Declarations.MessageDeclarationAnnotation;

            if (annotation is null)
            {
                var empty = ImmutableDictionary.Create<INamedTypeSymbol, ImmutableHashSet<INamedTypeSymbol>>(SymbolEqualityComparer.Default);
                Volatile.Write(ref _declaringAttributesByValueType, empty);
                return empty;
            }

            var map = new Dictionary<INamedTypeSymbol, ImmutableHashSet<INamedTypeSymbol>.Builder>(SymbolEqualityComparer.Default);
            var assemblies = GetDeclaringAttributeAssemblies(cancellationToken);
            var namespaces = new Stack<INamespaceSymbol>();
            var types = new Stack<INamedTypeSymbol>();

            foreach (var assembly in assemblies)
            {
                cancellationToken.ThrowIfCancellationRequested();

                foreach (var module in assembly.Modules)
                {
                    namespaces.Push(module.GlobalNamespace);

                    while (namespaces.Count > 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var currentNamespace = namespaces.Pop();

                        foreach (var member in currentNamespace.GetMembers())
                        {
                            if (member is INamespaceSymbol nestedNamespace)
                            {
                                namespaces.Push(nestedNamespace);
                            }
                            else if (member is INamedTypeSymbol namedType)
                            {
                                types.Push(namedType);

                                while (types.Count > 0)
                                {
                                    var currentType = types.Pop();

                                    if (symbols.DerivesFromSystemAttribute(currentType))
                                    {
                                        foreach (var attribute in currentType.GetAttributes())
                                        {
                                            if (!SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, annotation) ||
                                                attribute.ConstructorArguments.Length == 0)
                                            {
                                                continue;
                                            }

                                            if (attribute.ConstructorArguments[0].Value is INamedTypeSymbol declaredValue)
                                            {
                                                if (!map.TryGetValue(declaredValue, out var set))
                                                {
                                                    set = ImmutableHashSet.CreateBuilder<INamedTypeSymbol>(SymbolEqualityComparer.Default);
                                                    map[declaredValue] = set;
                                                }

                                                set.Add(currentType);
                                            }
                                        }
                                    }

                                    foreach (var nestedType in currentType.GetTypeMembers())
                                    {
                                        types.Push(nestedType);
                                    }
                                }
                            }
                        }
                    }
                }
            }

            var resultBuilder = ImmutableDictionary.CreateBuilder<INamedTypeSymbol, ImmutableHashSet<INamedTypeSymbol>>(SymbolEqualityComparer.Default);

            foreach (var entry in map)
            {
                resultBuilder[entry.Key] = entry.Value.ToImmutable();
            }

            Interlocked.Increment(ref _declaringAttributeWalkCount);
            var result = resultBuilder.ToImmutable();
            Volatile.Write(ref _declaringAttributesByValueType, result);
            return result;
        }
    }

    private ImmutableArray<IAssemblySymbol> ComputeReachableAssemblies(
        bool includeLiteBusAssemblies,
        IAssemblySymbol? targetRootAssembly,
        CancellationToken cancellationToken)
    {
        var allReferenced = new List<IAssemblySymbol>();
        var byName = new Dictionary<string, IAssemblySymbol>(StringComparer.OrdinalIgnoreCase);

        foreach (var reference in Compilation.References)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (Compilation.GetAssemblyOrModuleSymbol(reference) is not IAssemblySymbol assemblySymbol ||
                SymbolEqualityComparer.Default.Equals(assemblySymbol, Compilation.Assembly))
            {
                continue;
            }

            if (byName.ContainsKey(assemblySymbol.Name))
            {
                continue;
            }

            byName[assemblySymbol.Name] = assemblySymbol;
            allReferenced.Add(assemblySymbol);
        }

        if (allReferenced.Count == 0)
        {
            return ImmutableArray<IAssemblySymbol>.Empty;
        }

        var rootAssemblies = new HashSet<IAssemblySymbol>(SymbolEqualityComparer.Default);
        var rootNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (targetRootAssembly is not null)
        {
            rootAssemblies.Add(targetRootAssembly);
            rootNames.Add(targetRootAssembly.Name);
        }
        else
        {
            foreach (var symbolAssembly in Symbols.LiteBusSymbolAssemblies)
            {
                rootAssemblies.Add(symbolAssembly);
                rootNames.Add(symbolAssembly.Name);
            }
        }

        var memo = new Dictionary<IAssemblySymbol, bool>(SymbolEqualityComparer.Default);
        var visiting = new HashSet<IAssemblySymbol>(SymbolEqualityComparer.Default);
        var eligible = new List<IAssemblySymbol>();

        foreach (var assembly in allReferenced)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (IsFrameworkAssembly(assembly.Name))
            {
                continue;
            }

            if (!includeLiteBusAssemblies && assembly.Name.StartsWith("LiteBus", StringComparison.Ordinal))
            {
                continue;
            }

            if (ReachesTarget(assembly, targetRootAssembly is null, rootAssemblies, rootNames, byName, memo, visiting))
            {
                eligible.Add(assembly);
            }
        }

        eligible.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Name, right.Name));
        return [.. eligible];
    }

    private static bool ReachesTarget(
        IAssemblySymbol assembly,
        bool matchAnyLiteBusName,
        HashSet<IAssemblySymbol> rootAssemblies,
        HashSet<string> rootNames,
        Dictionary<string, IAssemblySymbol> byName,
        Dictionary<IAssemblySymbol, bool> memo,
        HashSet<IAssemblySymbol> visiting)
    {
        if (memo.TryGetValue(assembly, out var cached))
        {
            return cached;
        }

        if (IsFrameworkAssembly(assembly.Name))
        {
            memo[assembly] = false;
            return false;
        }

        if (rootAssemblies.Contains(assembly) ||
            (matchAnyLiteBusName && assembly.Name.StartsWith("LiteBus", StringComparison.Ordinal)))
        {
            memo[assembly] = true;
            return true;
        }

        if (!visiting.Add(assembly))
        {
            return false;
        }

        var reaches = false;

        foreach (var module in assembly.Modules)
        {
            foreach (var referencedSymbol in module.ReferencedAssemblySymbols)
            {
                var refName = referencedSymbol.Name;

                if (IsFrameworkAssembly(refName))
                {
                    continue;
                }

                if (rootAssemblies.Contains(referencedSymbol) ||
                    rootNames.Contains(refName) ||
                    (matchAnyLiteBusName && refName.StartsWith("LiteBus", StringComparison.Ordinal)))
                {
                    reaches = true;
                    break;
                }

                if (ReachesTarget(referencedSymbol, matchAnyLiteBusName, rootAssemblies, rootNames, byName, memo, visiting))
                {
                    reaches = true;
                    break;
                }
            }

            if (reaches)
            {
                break;
            }

            foreach (var identity in module.ReferencedAssemblies)
            {
                var refName = identity.Name;

                if (IsFrameworkAssembly(refName))
                {
                    continue;
                }

                if (rootNames.Contains(refName) ||
                    (matchAnyLiteBusName && refName.StartsWith("LiteBus", StringComparison.Ordinal)))
                {
                    reaches = true;
                    break;
                }

                if (byName.TryGetValue(refName, out var referencedAssembly) &&
                    ReachesTarget(referencedAssembly, matchAnyLiteBusName, rootAssemblies, rootNames, byName, memo, visiting))
                {
                    reaches = true;
                    break;
                }
            }

            if (reaches)
            {
                break;
            }
        }

        visiting.Remove(assembly);
        memo[assembly] = reaches;
        return reaches;
    }

    private static bool IsFrameworkAssembly(string assemblyName)
    {
        return assemblyName.StartsWith("System", StringComparison.Ordinal) ||
               assemblyName.StartsWith("Microsoft", StringComparison.Ordinal) ||
               assemblyName.StartsWith("netstandard", StringComparison.Ordinal) ||
               string.Equals(assemblyName, "mscorlib", StringComparison.Ordinal);
    }
}
