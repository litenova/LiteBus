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
    /// <summary>
    ///     Weakly associates one shared cache instance with each Roslyn compilation.
    /// </summary>
    private static readonly ConditionalWeakTable<Compilation, LiteBusCompilationCache> Cache = new();

    /// <summary>
    ///     Lazily resolves all well-known LiteBus symbols once per compilation.
    /// </summary>
    private readonly Lazy<LiteBusKnownSymbols> _symbols;

    /// <summary>
    ///     Lock-free cache for ad-hoc metadata name lookups outside <see cref="LiteBusKnownSymbols" />.
    /// </summary>
    private readonly ConcurrentDictionary<string, INamedTypeSymbol?> _adHocTypes = new(StringComparer.Ordinal);

    /// <summary>
    ///     Synchronizes lazy initialization of compilation-end referenced-assembly indexes.
    /// </summary>
    private readonly object _indexGate = new();

    /// <summary>
    ///     Cached syntax tree position map built lazily at compilation end.
    /// </summary>
    private Dictionary<SyntaxTree, int>? _syntaxTreeOrder;

    /// <summary>
    ///     Cached non-LiteBus referenced assemblies that reference any LiteBus assembly directly or transitively.
    /// </summary>
    private ImmutableArray<IAssemblySymbol> _liteBusReferencingAssemblies;

    /// <summary>
    ///     Indicates whether <see cref="_liteBusReferencingAssemblies" /> has been computed.
    /// </summary>
    private bool _hasLiteBusReferencingAssemblies;

    /// <summary>
    ///     Cached referenced assemblies that may declare <c>[MessageDeclaration]</c> attributes.
    /// </summary>
    private ImmutableArray<IAssemblySymbol> _declaringAttributeAssemblies;

    /// <summary>
    ///     Indicates whether <see cref="_declaringAttributeAssemblies" /> has been computed.
    /// </summary>
    private bool _hasDeclaringAttributeAssemblies;

    /// <summary>
    ///     Cached single-pass referenced-assembly index for compilation-end rules.
    /// </summary>
    private ReferencedAssemblyIndex? _referencedAssemblyIndex;

    /// <summary>
    ///     Cached map from declaration value types to referenced attribute classes annotated with
    ///     <c>[MessageDeclaration]</c>.
    /// </summary>
    private ImmutableDictionary<INamedTypeSymbol, ImmutableHashSet<INamedTypeSymbol>>? _declaringAttributesByValueType;

    /// <summary>
    ///     Counts how many times the referenced-assembly index walk executed for this compilation.
    /// </summary>
    private int _referencedAssemblyWalkCount;

    /// <summary>
    ///     Counts how many times the declaring-attribute walk executed for this compilation.
    /// </summary>
    private int _declaringAttributeWalkCount;

    /// <summary>
    ///     Records how many referenced assemblies were scanned during the referenced-assembly index walk.
    /// </summary>
    private int _scannedReferencedAssemblyCount;

    /// <summary>
    ///     Initializes a new instance of the <see cref="LiteBusCompilationCache" /> class.
    /// </summary>
    /// <param name="compilation">The compilation this cache serves.</param>
    private LiteBusCompilationCache(Compilation compilation)
    {
        Compilation = compilation;
        _symbols = new Lazy<LiteBusKnownSymbols>(
            () => new LiteBusKnownSymbols(Compilation),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>
    ///     Gets the shared cache for <paramref name="compilation" />.
    /// </summary>
    /// <param name="compilation">The compilation being analyzed.</param>
    /// <returns>The shared compilation cache.</returns>
    internal static LiteBusCompilationCache Get(Compilation compilation)
    {
        if (compilation is null)
        {
            throw new ArgumentNullException(nameof(compilation));
        }

        return Cache.GetValue(compilation, static target => new LiteBusCompilationCache(target));
    }

    /// <summary>
    ///     Gets the compilation this cache serves.
    /// </summary>
    internal Compilation Compilation { get; }

    /// <summary>
    ///     Gets the pre-resolved lock-free LiteBus symbol table for this compilation.
    /// </summary>
    internal LiteBusKnownSymbols Symbols => _symbols.Value;

    /// <summary>
    ///     Gets the number of times the referenced-assembly index walk executed for this compilation.
    /// </summary>
    internal int ReferencedAssemblyWalkCount => Volatile.Read(ref _referencedAssemblyWalkCount);

    /// <summary>
    ///     Gets the number of times the declaring-attribute walk executed for this compilation.
    /// </summary>
    internal int DeclaringAttributeWalkCount => Volatile.Read(ref _declaringAttributeWalkCount);

    /// <summary>
    ///     Gets the number of referenced assemblies walked by <see cref="GetReferencedAssemblyIndex" />.
    /// </summary>
    internal int ScannedReferencedAssemblyCount => Volatile.Read(ref _scannedReferencedAssemblyCount);

    /// <summary>
    ///     Resolves an arbitrary metadata name once per compilation without locking on reads.
    /// </summary>
    /// <param name="metadataName">The fully qualified metadata name.</param>
    /// <returns>The resolved symbol, or <see langword="null" /> when absent.</returns>
    internal INamedTypeSymbol? GetTypeByMetadataName(string metadataName)
    {
        if (_adHocTypes.TryGetValue(metadataName, out var cached))
        {
            return cached;
        }

        var resolved = Compilation.GetTypeByMetadataName(metadataName);
        return _adHocTypes.GetOrAdd(metadataName, resolved);
    }

    /// <summary>
    ///     Gets the cached syntax tree position map for deterministic compilation-end ordering.
    /// </summary>
    /// <returns>A dictionary mapping each syntax tree in the compilation to its zero-based index.</returns>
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

    /// <summary>
    ///     Gets the non-LiteBus referenced assemblies that reference any LiteBus assembly directly or transitively,
    ///     ordered by assembly name.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The eligible referenced assemblies.</returns>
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

    /// <summary>
    ///     Gets the referenced assemblies (including LiteBus packages) that reference the assembly declaring
    ///     <c>[MessageDeclaration]</c> directly or transitively, ordered by assembly name.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The referenced assemblies that may declare <c>[MessageDeclaration]</c>-annotated attributes.</returns>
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

    /// <summary>
    ///     Gets the single-pass referenced-assembly index for this compilation.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The populated referenced-assembly index.</returns>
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

    /// <summary>
    ///     Computes the referenced assemblies that reach LiteBus (or one specific root assembly) directly or
    ///     transitively, ordered by assembly name.
    /// </summary>
    /// <param name="includeLiteBusAssemblies">
    ///     When <see langword="true" />, keeps <c>LiteBus.*</c> assemblies in the result; when <see langword="false" />,
    ///     excludes them so only application assemblies remain.
    /// </param>
    /// <param name="targetRootAssembly">
    ///     Optional specific root assembly to test reachability against; when <see langword="null" />, any LiteBus
    ///     assembly or assembly declaring a resolved LiteBus symbol counts as a root.
    /// </param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The matching referenced assemblies in deterministic ordinal name order.</returns>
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

    /// <summary>
    ///     Determines whether an assembly is a target root or reaches one through its module references.
    /// </summary>
    /// <param name="assembly">The candidate assembly.</param>
    /// <param name="matchAnyLiteBusName">When <see langword="true" />, any <c>LiteBus*</c> reference counts as a root.</param>
    /// <param name="rootAssemblies">The exact target root assembly symbols.</param>
    /// <param name="rootNames">The target root assembly names.</param>
    /// <param name="byName">Map of compilation-referenced assemblies by simple name.</param>
    /// <param name="memo">Memoized reachability results.</param>
    /// <param name="visiting">Cycle-detection set for the active traversal.</param>
    /// <returns><see langword="true" /> when the assembly reaches a target root; otherwise, <see langword="false" />.</returns>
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

    /// <summary>
    ///     Determines whether an assembly name belongs to the .NET BCL or Microsoft framework libraries.
    /// </summary>
    /// <param name="assemblyName">The simple assembly name.</param>
    /// <returns><see langword="true" /> when the assembly is a framework assembly; otherwise, <see langword="false" />.</returns>
    private static bool IsFrameworkAssembly(string assemblyName)
    {
        return assemblyName.StartsWith("System", StringComparison.Ordinal) ||
               assemblyName.StartsWith("Microsoft", StringComparison.Ordinal) ||
               assemblyName.StartsWith("netstandard", StringComparison.Ordinal) ||
               string.Equals(assemblyName, "mscorlib", StringComparison.Ordinal);
    }
}
