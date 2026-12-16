using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports handler type names that appear in multiple assemblies and may be registered twice.
/// </summary>
/// <remarks>
///     <para>
///         The rule inspects handler types visible in the analyzed compilation and in the global namespace of each
///         referenced assembly that references LiteBus. Sibling module assemblies that do not reference each other
///         cannot see one another during their own compilation, and reference assemblies that strip non-public types
///         omit <c>internal</c> handlers from metadata.
///     </para>
///     <para>
///         Modular hosts that keep handlers <c>internal</c> and register them with <c>RegisterFromAssembly</c> are
///         also protected by runtime composition validation: startup validation in the outbox and event modules and
///         the composition summary inspect the handlers actually registered in the message registry and report
///         handlers from distinct assemblies that share one simple name for one message type.
///     </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DuplicateHandlerAcrossAssembliesAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.DuplicateHandlerAcrossAssemblies];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(AnalyzeCompilationStart);
    }

    /// <summary>
    ///     Gathers handler registrations for one compilation.
    /// </summary>
    /// <param name="context">The compilation start analysis context.</param>
    private static void AnalyzeCompilationStart(CompilationStartAnalysisContext context)
    {
        var cache = LiteBusCompilationCache.Get(context.Compilation);

        if (!cache.Symbols.HasAnyHandlerInterface)
        {
            return;
        }

        var collector = new HandlerRegistrationCollector(new LiteBusTypeCache(context.Compilation));

        context.RegisterSymbolAction(
            symbolContext => AnalyzeSymbol(symbolContext, collector),
            SymbolKind.NamedType);

        context.RegisterCompilationEndAction(
            endContext => AnalyzeCompilationEnd(endContext, cache, collector));
    }

    /// <summary>
    ///     Adds the handler registrations declared on one type symbol.
    /// </summary>
    /// <param name="context">The symbol analysis context.</param>
    /// <param name="collector">The handler registration collector.</param>
    private static void AnalyzeSymbol(SymbolAnalysisContext context, HandlerRegistrationCollector collector)
    {
        if (context.Symbol is INamedTypeSymbol symbol)
        {
            collector.Add(symbol);
        }
    }

    /// <summary>
    ///     Reports handler names duplicated across assemblies.
    /// </summary>
    /// <param name="context">The compilation analysis context.</param>
    /// <param name="cache">The shared per-compilation cache.</param>
    /// <param name="collector">The handler registration collector.</param>
    /// <remarks>
    ///     Names are reported in the order their first registration appears: source registrations in discovery
    ///     order, then registrations from the shared referenced-assembly index. A referenced registration whose
    ///     handler type was declared in the analyzed assembly is skipped, so one handler type is never counted
    ///     twice. The diagnostic names the first two assemblies in ordinal order, as the descriptor provides two
    ///     assembly arguments.
    /// </remarks>
    private static void AnalyzeCompilationEnd(
        CompilationAnalysisContext context,
        LiteBusCompilationCache cache,
        HandlerRegistrationCollector collector)
    {
        var firstLocationByName = new Dictionary<string, Location>(StringComparer.Ordinal);
        var assembliesByName = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var nameOrder = new List<string>();
        var sourceHandlerTypes = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);

        foreach (var registration in collector.ToSourceRegistrations())
        {
            sourceHandlerTypes.Add(registration.HandlerType);
            ConsiderRegistration(registration, firstLocationByName, assembliesByName, nameOrder);
        }

        var referencedHandlers = cache.GetReferencedAssemblyIndex(context.CancellationToken).Handlers;

        foreach (var registration in referencedHandlers)
        {
            if (sourceHandlerTypes.Contains(registration.HandlerType))
            {
                continue;
            }

            ConsiderRegistration(registration, firstLocationByName, assembliesByName, nameOrder);
        }

        foreach (var name in nameOrder)
        {
            context.CancellationToken.ThrowIfCancellationRequested();

            var assemblies = assembliesByName[name];

            if (assemblies.Count < 2)
            {
                continue;
            }

            var sorted = new string[assemblies.Count];
            assemblies.CopyTo(sorted);
            Array.Sort(sorted, StringComparer.Ordinal);

            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.DuplicateHandlerAcrossAssemblies,
                firstLocationByName[name],
                name,
                sorted[0],
                sorted[1]));
        }
    }

    /// <summary>
    ///     Records one registration under its handler simple name.
    /// </summary>
    /// <param name="registration">The handler registration to consider.</param>
    /// <param name="firstLocationByName">The first registration location seen for each handler name.</param>
    /// <param name="assembliesByName">The assemblies seen for each handler name.</param>
    /// <param name="nameOrder">The handler names in first-appearance order.</param>
    private static void ConsiderRegistration(
        HandlerRegistration registration,
        Dictionary<string, Location> firstLocationByName,
        Dictionary<string, HashSet<string>> assembliesByName,
        List<string> nameOrder)
    {
        var name = registration.HandlerType.Name;

        if (!assembliesByName.TryGetValue(name, out var assemblies))
        {
            assemblies = new HashSet<string>(StringComparer.Ordinal);
            assembliesByName.Add(name, assemblies);
            firstLocationByName.Add(name, registration.Location);
            nameOrder.Add(name);
        }

        assemblies.Add(registration.HandlerType.ContainingAssembly.Name);
    }
}
