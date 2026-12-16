using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports command handlers that inject external side-effect types through their constructor.
/// </summary>
/// <remarks>
///     <para>
///         A command handler that acts on the outside world, an HTTP API, a file share, or a device, before the
///         unit of work commits leaves effects the commit cannot roll back. The call belongs behind the
///         transactional outbox or in a completion handler that runs after the commit.
///     </para>
///     <para>
///         The default forbidden types are <c>System.Net.Http.HttpClient</c> and
///         <c>System.Net.Http.IHttpClientFactory</c>. Set <c>litebus.LB1024.forbidden_types</c> in
///         <c>.editorconfig</c> to a comma-separated list of metadata names to replace them; a configured value
///         that names nothing reports nothing. Names that do not resolve are ignored.
///     </para>
///     <para>
///         Disabled by default. Enable with <c>dotnet_diagnostic.LB1024.severity = warning</c> once the codebase is
///         ready to keep outside-world calls out of command handlers.
///     </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ExternalSideEffectInCommandHandlerAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    ///     The <c>.editorconfig</c> key naming the forbidden side-effect types.
    /// </summary>
    internal const string ForbiddenTypesOption = "litebus.LB1024.forbidden_types";

    /// <summary>
    ///     The forbidden side-effect types used when the option is not configured.
    /// </summary>
    private static readonly string[] DefaultForbiddenTypeMetadataNames =
    [
        "System.Net.Http.HttpClient",
        "System.Net.Http.IHttpClientFactory"
    ];

    /// <summary>
    ///     Messaging-level main handler interfaces, reported only for command message types.
    /// </summary>
    private static readonly string[] MessagingHandlerInterfaceMetadataNames =
    [
        "LiteBus.Messaging.Abstractions.IAsyncMessageHandler`1",
        "LiteBus.Messaging.Abstractions.IAsyncMessageHandler`2",
        "LiteBus.Messaging.Abstractions.IMessageHandler`2"
    ];

    /// <summary>
    ///     The separators accepted between type names in the configured list.
    /// </summary>
    private static readonly char[] NameSeparators = [',', ';'];

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.ExternalSideEffectInCommandHandler];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(RegisterExternalSideEffectAnalysis);
    }

    /// <summary>
    ///     Registers the per-type analysis when the compilation references a command handler contract.
    /// </summary>
    /// <param name="context">The compilation start analysis context.</param>
    /// <remarks>
    ///     The messaging-level main handler interfaces are resolved once here through the shared per-compilation
    ///     cache. The default forbidden types resolve lazily on first use and the configured forbidden type lists
    ///     resolve once per distinct configured value, both held in per-compilation state captured here, so a
    ///     constructor parameter never triggers a fresh metadata name lookup.
    /// </remarks>
    private static void RegisterExternalSideEffectAnalysis(CompilationStartAnalysisContext context)
    {
        var cache = LiteBusCompilationCache.Get(context.Compilation);
        var symbols = cache.Symbols;
        var messagingHandlers = ResolveHandlerInterfaces(cache, MessagingHandlerInterfaceMetadataNames);

        if (symbols.ICommandHandler is null &&
            symbols.ICommandHandlerWithResult is null &&
            messagingHandlers.IsEmpty)
        {
            return;
        }

        var defaultForbiddenTypes = new Lazy<ImmutableArray<(string MetadataName, INamedTypeSymbol Symbol)>>(
            () => ResolveForbiddenTypes(cache, DefaultForbiddenTypeMetadataNames),
            LazyThreadSafetyMode.ExecutionAndPublication);
        var configuredForbiddenTypes = new ConcurrentDictionary<string, ImmutableArray<(string MetadataName, INamedTypeSymbol Symbol)>>(StringComparer.Ordinal);

        context.RegisterSymbolAction(
            symbolContext => AnalyzeNamedType(
                symbolContext,
                symbols,
                messagingHandlers,
                defaultForbiddenTypes,
                configuredForbiddenTypes,
                cache),
            SymbolKind.NamedType);
    }

    /// <summary>
    ///     Resolves handler interface symbols by metadata name once for one compilation.
    /// </summary>
    /// <param name="cache">The shared per-compilation cache.</param>
    /// <param name="metadataNames">The handler interface metadata names.</param>
    /// <returns>The handler interfaces that resolved in the compilation.</returns>
    private static ImmutableArray<INamedTypeSymbol> ResolveHandlerInterfaces(
        LiteBusCompilationCache cache,
        string[] metadataNames)
    {
        var builder = ImmutableArray.CreateBuilder<INamedTypeSymbol>();

        foreach (var metadataName in metadataNames)
        {
            var resolved = cache.GetTypeByMetadataName(metadataName);

            if (resolved is not null)
            {
                builder.Add(resolved);
            }
        }

        return builder.ToImmutable();
    }

    /// <summary>
    ///     Resolves forbidden type metadata names to symbols once for one compilation.
    /// </summary>
    /// <param name="cache">The shared per-compilation cache.</param>
    /// <param name="metadataNames">The forbidden type metadata names.</param>
    /// <returns>The resolved forbidden types paired with their metadata names.</returns>
    /// <remarks>
    ///     Resolution goes through the shared per-compilation cache, so each distinct name costs one metadata lookup
    ///     per compilation regardless of how many constructors the rule inspects. Names that do not resolve are
    ///     omitted from the result.
    /// </remarks>
    private static ImmutableArray<(string MetadataName, INamedTypeSymbol Symbol)> ResolveForbiddenTypes(
        LiteBusCompilationCache cache,
        IEnumerable<string> metadataNames)
    {
        var builder = ImmutableArray.CreateBuilder<(string MetadataName, INamedTypeSymbol Symbol)>();

        foreach (var metadataName in metadataNames)
        {
            var resolved = cache.GetTypeByMetadataName(metadataName);

            if (resolved is not null)
            {
                builder.Add((metadataName, resolved));
            }
        }

        return builder.ToImmutable();
    }

    /// <summary>
    ///     Reports public constructor parameters whose type is a forbidden side-effect type.
    /// </summary>
    /// <param name="context">The symbol analysis context.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <param name="messagingHandlers">The resolved messaging-level main handler interfaces.</param>
    /// <param name="defaultForbiddenTypes">The lazily resolved default forbidden types for this compilation.</param>
    /// <param name="configuredForbiddenTypes">
    ///     Per-compilation cache from one raw configured value to its resolved forbidden types.
    /// </param>
    /// <param name="cache">The shared per-compilation cache.</param>
    /// <remarks>
    ///     Only public constructors are inspected, matching the transactional-constructor rules: a private test-seam
    ///     constructor is never called by the container, so its parameters are not injected dependencies.
    /// </remarks>
    private static void AnalyzeNamedType(
        SymbolAnalysisContext context,
        LiteBusKnownSymbols symbols,
        ImmutableArray<INamedTypeSymbol> messagingHandlers,
        Lazy<ImmutableArray<(string MetadataName, INamedTypeSymbol Symbol)>> defaultForbiddenTypes,
        ConcurrentDictionary<string, ImmutableArray<(string MetadataName, INamedTypeSymbol Symbol)>> configuredForbiddenTypes,
        LiteBusCompilationCache cache)
    {
        if (context.Symbol is not INamedTypeSymbol handlerType ||
            !SymbolEqualityComparer.Default.Equals(handlerType.ContainingAssembly, context.Compilation.Assembly))
        {
            return;
        }

        if (!CommandHandlerAnalysis.IsCommandHandler(handlerType, symbols, messagingHandlers))
        {
            return;
        }

        foreach (var constructor in handlerType.InstanceConstructors.Where(constructor => constructor.DeclaredAccessibility == Accessibility.Public))
        {
            var forbiddenTypes = GetForbiddenTypes(context, constructor, defaultForbiddenTypes, configuredForbiddenTypes, cache);

            if (forbiddenTypes.IsEmpty)
            {
                continue;
            }

            foreach (var parameter in constructor.Parameters)
            {
                ReportIfForbidden(context, handlerType, parameter, forbiddenTypes);
            }
        }
    }

    /// <summary>
    ///     Gets the forbidden side-effect types configured for the constructor's syntax tree.
    /// </summary>
    /// <param name="context">The symbol analysis context.</param>
    /// <param name="constructor">The constructor symbol.</param>
    /// <param name="defaultForbiddenTypes">The lazily resolved default forbidden types for this compilation.</param>
    /// <param name="configuredForbiddenTypes">
    ///     Per-compilation cache from one raw configured value to its resolved forbidden types.
    /// </param>
    /// <param name="cache">The shared per-compilation cache.</param>
    /// <returns>The resolved forbidden types, or the defaults when nothing is configured.</returns>
    /// <remarks>
    ///     A configured value is split and resolved once per compilation and then served from
    ///     <paramref name="configuredForbiddenTypes" />, keyed by the raw value, so two trees sharing one global
    ///     setting share one resolution and a per-tree override keeps its own entry.
    /// </remarks>
    private static ImmutableArray<(string MetadataName, INamedTypeSymbol Symbol)> GetForbiddenTypes(
        SymbolAnalysisContext context,
        IMethodSymbol constructor,
        Lazy<ImmutableArray<(string MetadataName, INamedTypeSymbol Symbol)>> defaultForbiddenTypes,
        ConcurrentDictionary<string, ImmutableArray<(string MetadataName, INamedTypeSymbol Symbol)>> configuredForbiddenTypes,
        LiteBusCompilationCache cache)
    {
        var tree = constructor.DeclaringSyntaxReferences.FirstOrDefault()?.SyntaxTree;

        if (tree is not null &&
            context.Options.AnalyzerConfigOptionsProvider.GetOptions(tree).TryGetValue(ForbiddenTypesOption, out var treeValue) &&
            treeValue is not null)
        {
            return ResolveConfiguredForbiddenTypes(treeValue, configuredForbiddenTypes, cache);
        }

        if (context.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue(ForbiddenTypesOption, out var globalValue) &&
            globalValue is not null)
        {
            return ResolveConfiguredForbiddenTypes(globalValue, configuredForbiddenTypes, cache);
        }

        return defaultForbiddenTypes.Value;
    }

    /// <summary>
    ///     Gets the resolved forbidden types for one raw configured value, resolving it once per compilation.
    /// </summary>
    /// <param name="value">The raw configuration value.</param>
    /// <param name="configuredForbiddenTypes">
    ///     Per-compilation cache from one raw configured value to its resolved forbidden types.
    /// </param>
    /// <param name="cache">The shared per-compilation cache.</param>
    /// <returns>The resolved forbidden types named by the value.</returns>
    private static ImmutableArray<(string MetadataName, INamedTypeSymbol Symbol)> ResolveConfiguredForbiddenTypes(
        string value,
        ConcurrentDictionary<string, ImmutableArray<(string MetadataName, INamedTypeSymbol Symbol)>> configuredForbiddenTypes,
        LiteBusCompilationCache cache)
    {
        if (configuredForbiddenTypes.TryGetValue(value, out var cached))
        {
            return cached;
        }

        var resolved = ResolveForbiddenTypes(cache, SplitConfiguredNames(value));
        return configuredForbiddenTypes.GetOrAdd(value, resolved);
    }

    /// <summary>
    ///     Splits one configured value into metadata names.
    /// </summary>
    /// <param name="value">The raw configuration value.</param>
    /// <returns>The trimmed, non-empty names in configuration order.</returns>
    private static List<string> SplitConfiguredNames(string value)
    {
        List<string> names = [];

        foreach (var part in value.Split(NameSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            var name = part.Trim();

            if (name.Length > 0)
            {
                names.Add(name);
            }
        }

        return names;
    }

    /// <summary>
    ///     Reports a diagnostic when the parameter type is a forbidden side-effect type.
    /// </summary>
    /// <param name="context">The symbol analysis context.</param>
    /// <param name="handlerType">The command handler type symbol.</param>
    /// <param name="parameter">The constructor parameter symbol.</param>
    /// <param name="forbiddenTypes">The resolved forbidden types paired with their metadata names.</param>
    private static void ReportIfForbidden(
        SymbolAnalysisContext context,
        INamedTypeSymbol handlerType,
        IParameterSymbol parameter,
        ImmutableArray<(string MetadataName, INamedTypeSymbol Symbol)> forbiddenTypes)
    {
        var forbiddenName = GetForbiddenMetadataName(parameter.Type, forbiddenTypes);

        if (forbiddenName is null)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.ExternalSideEffectInCommandHandler,
            LiteBusSymbols.GetDiagnosticLocation(
                context.Compilation,
                parameter.Locations.FirstOrDefault() ?? Location.None),
            handlerType.Name,
            forbiddenName));
    }

    /// <summary>
    ///     Gets the forbidden metadata name matched by the parameter type, if any.
    /// </summary>
    /// <param name="parameterType">The parameter type symbol.</param>
    /// <param name="forbiddenTypes">The resolved forbidden types paired with their metadata names.</param>
    /// <returns>The matched metadata name, if the parameter type is forbidden.</returns>
    private static string? GetForbiddenMetadataName(
        ITypeSymbol parameterType,
        ImmutableArray<(string MetadataName, INamedTypeSymbol Symbol)> forbiddenTypes)
    {
        foreach (var forbiddenType in forbiddenTypes)
        {
            if (IsForbiddenType(parameterType, forbiddenType.Symbol))
            {
                return forbiddenType.MetadataName;
            }
        }

        return null;
    }

    /// <summary>
    ///     Determines whether the parameter type is the forbidden type, derives from it, or implements it.
    /// </summary>
    /// <param name="parameterType">The parameter type symbol.</param>
    /// <param name="forbidden">The forbidden type symbol.</param>
    /// <returns><see langword="true" /> when the parameter type is forbidden; otherwise, <see langword="false" />.</returns>
    private static bool IsForbiddenType(ITypeSymbol parameterType, INamedTypeSymbol forbidden)
    {
        for (var current = parameterType; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, forbidden))
            {
                return true;
            }
        }

        foreach (var candidate in parameterType.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, forbidden))
            {
                return true;
            }
        }

        return false;
    }
}
