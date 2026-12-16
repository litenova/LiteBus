using System.Collections.Generic;
using System.Collections.Immutable;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports duplicate query and stream query handlers for the same query type.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DuplicateQueryHandlerAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.DuplicateQueryHandler];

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

        if (!cache.Symbols.HasPipelineInterface("query") &&
            !cache.Symbols.HasPipelineInterface("stream query"))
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
    ///     Reports duplicate query and stream query handlers within a compilation.
    /// </summary>
    /// <param name="context">The compilation analysis context.</param>
    /// <param name="cache">The shared per-compilation cache.</param>
    /// <param name="collector">The handler registration collector.</param>
    /// <remarks>
    ///     Source registrations are considered in discovery order before the registrations from the shared
    ///     referenced-assembly index, so the diagnostic order and the reported locations match the ordering the
    ///     shared collector produced. A referenced registration whose handler type was declared in the analyzed
    ///     assembly is skipped, so one handler type is never counted twice.
    /// </remarks>
    private static void AnalyzeCompilationEnd(
        CompilationAnalysisContext context,
        LiteBusCompilationCache cache,
        HandlerRegistrationCollector collector)
    {
        var sourceRegistrations = collector.ToSourceRegistrations();
        var referencedHandlers = cache.GetReferencedAssemblyIndex(context.CancellationToken).Handlers;

        ReportDuplicateHandlers(context, sourceRegistrations, referencedHandlers, "query");
        ReportDuplicateHandlers(context, sourceRegistrations, referencedHandlers, "stream query");
    }

    /// <summary>
    ///     Reports the first two handlers registered for each query type that has more than one in one pipeline.
    /// </summary>
    /// <param name="context">The compilation analysis context.</param>
    /// <param name="sourceRegistrations">The handler registrations declared in the analyzed assembly.</param>
    /// <param name="referencedHandlers">The handler registrations declared in eligible referenced assemblies.</param>
    /// <param name="pipeline">The handler pipeline stage name.</param>
    private static void ReportDuplicateHandlers(
        CompilationAnalysisContext context,
        ImmutableArray<HandlerRegistration> sourceRegistrations,
        ImmutableArray<HandlerRegistration> referencedHandlers,
        string pipeline)
    {
        var firstByMessageType = new Dictionary<ITypeSymbol, HandlerRegistration>(SymbolEqualityComparer.Default);
        var secondByMessageType = new Dictionary<ITypeSymbol, HandlerRegistration>(SymbolEqualityComparer.Default);
        var messageTypeOrder = new List<ITypeSymbol>();
        var sourceHandlerTypes = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);

        foreach (var registration in sourceRegistrations)
        {
            sourceHandlerTypes.Add(registration.HandlerType);
            ConsiderRegistration(registration, pipeline, firstByMessageType, secondByMessageType, messageTypeOrder);
        }

        foreach (var registration in referencedHandlers)
        {
            if (sourceHandlerTypes.Contains(registration.HandlerType))
            {
                continue;
            }

            ConsiderRegistration(registration, pipeline, firstByMessageType, secondByMessageType, messageTypeOrder);
        }

        foreach (var messageType in messageTypeOrder)
        {
            context.CancellationToken.ThrowIfCancellationRequested();

            if (!secondByMessageType.TryGetValue(messageType, out var second))
            {
                continue;
            }

            var first = firstByMessageType[messageType];

            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.DuplicateQueryHandler,
                second.Location,
                HandlerAnalysis.GetMessageTypeDisplay(first.MessageType),
                first.HandlerType.Name,
                second.HandlerType.Name));
        }
    }

    /// <summary>
    ///     Records one registration as the first or second handler for its message type.
    /// </summary>
    /// <param name="registration">The handler registration to consider.</param>
    /// <param name="pipeline">The handler pipeline stage name.</param>
    /// <param name="firstByMessageType">The first registration seen for each message type.</param>
    /// <param name="secondByMessageType">The second registration seen for each message type.</param>
    /// <param name="messageTypeOrder">The message types in first-appearance order.</param>
    private static void ConsiderRegistration(
        HandlerRegistration registration,
        string pipeline,
        Dictionary<ITypeSymbol, HandlerRegistration> firstByMessageType,
        Dictionary<ITypeSymbol, HandlerRegistration> secondByMessageType,
        List<ITypeSymbol> messageTypeOrder)
    {
        if (registration.Pipeline != pipeline)
        {
            return;
        }

        if (!firstByMessageType.ContainsKey(registration.MessageType))
        {
            firstByMessageType.Add(registration.MessageType, registration);
            messageTypeOrder.Add(registration.MessageType);
        }
        else if (!secondByMessageType.ContainsKey(registration.MessageType))
        {
            secondByMessageType.Add(registration.MessageType, registration);
        }
    }
}
