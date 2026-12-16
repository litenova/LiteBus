using System.Collections.Immutable;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports query and stream query types that have no main handler in the compilation.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MissingQueryHandlerAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.MissingQueryHandler];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(AnalyzeCompilationStart);
    }

    /// <summary>
    ///     Gathers handler registrations and query types for one compilation.
    /// </summary>
    /// <param name="context">The compilation start analysis context.</param>
    private static void AnalyzeCompilationStart(CompilationStartAnalysisContext context)
    {
        var cache = LiteBusCompilationCache.Get(context.Compilation);
        var symbols = cache.Symbols;

        if (symbols.IQuery is null && symbols.IQueryWithResult is null && symbols.IStreamQuery is null)
        {
            return;
        }

        var typeCache = new LiteBusTypeCache(context.Compilation);
        var handlers = new HandlerRegistrationCollector(typeCache);
        var queries = new MessageTypeCollector(typeCache, MessageKind.Query);
        var streamQueries = new MessageTypeCollector(typeCache, MessageKind.StreamQuery);

        context.RegisterSymbolAction(
            symbolContext => AnalyzeSymbol(symbolContext, handlers, queries, streamQueries),
            SymbolKind.NamedType);

        context.RegisterCompilationEndAction(
            endContext => AnalyzeCompilationEnd(endContext, cache, handlers, queries, streamQueries));
    }

    /// <summary>
    ///     Adds the handler and query facts declared on one type symbol.
    /// </summary>
    /// <param name="context">The symbol analysis context.</param>
    /// <param name="handlers">The handler registration collector.</param>
    /// <param name="queries">The query type collector.</param>
    /// <param name="streamQueries">The stream query type collector.</param>
    private static void AnalyzeSymbol(
        SymbolAnalysisContext context,
        HandlerRegistrationCollector handlers,
        MessageTypeCollector queries,
        MessageTypeCollector streamQueries)
    {
        if (context.Symbol is INamedTypeSymbol symbol)
        {
            handlers.Add(symbol);
            queries.Add(symbol);
            streamQueries.Add(symbol);
        }
    }

    /// <summary>
    ///     Reports query and stream query types without a main handler within a compilation.
    /// </summary>
    /// <param name="context">The compilation analysis context.</param>
    /// <param name="cache">The shared per-compilation cache.</param>
    /// <param name="handlers">The handler registration collector.</param>
    /// <param name="queries">The query type collector.</param>
    /// <param name="streamQueries">The stream query type collector.</param>
    /// <remarks>
    ///     Handler registrations, each pipeline handler lookup index, each open generic handler list, and the
    ///     referenced assembly index are each computed once and shared by the source pass and the referenced pass
    ///     for that pipeline.
    /// </remarks>
    private static void AnalyzeCompilationEnd(
        CompilationAnalysisContext context,
        LiteBusCompilationCache cache,
        HandlerRegistrationCollector handlers,
        MessageTypeCollector queries,
        MessageTypeCollector streamQueries)
    {
        var registrations = handlers.ToRegistrations(context.CancellationToken);
        var queryHandlerIndex = BuildHandlerIndex(registrations, "query");
        var queryOpenGenericHandlers = queries.ToOpenGenericMainHandlers(context.CancellationToken);
        var streamHandlerIndex = BuildHandlerIndex(registrations, "stream query");
        var streamOpenGenericHandlers = streamQueries.ToOpenGenericMainHandlers(context.CancellationToken);
        var referencedIndex = cache.GetReferencedAssemblyIndex(context.CancellationToken);

        ReportMissingHandlers(context, queryHandlerIndex, queryOpenGenericHandlers, queries);
        ReportMissingHandlers(context, streamHandlerIndex, streamOpenGenericHandlers, streamQueries);
        ReportMissingReferencedHandlers(
            context,
            referencedIndex,
            queryHandlerIndex,
            queryOpenGenericHandlers,
            MessageKind.Query);
        ReportMissingReferencedHandlers(
            context,
            referencedIndex,
            streamHandlerIndex,
            streamOpenGenericHandlers,
            MessageKind.StreamQuery);
    }

    /// <summary>
    ///     Builds the concrete handler lookup index for one pipeline stage.
    /// </summary>
    /// <param name="registrations">The discovered handler registrations from source and referenced assemblies.</param>
    /// <param name="pipeline">The handler pipeline stage name to index.</param>
    /// <returns>The lookup index over the registrations for <paramref name="pipeline" />.</returns>
    private static HandlerLookupIndex BuildHandlerIndex(
        ImmutableArray<HandlerRegistration> registrations,
        string pipeline)
    {
        var filtered = ImmutableArray.CreateBuilder<HandlerRegistration>();

        foreach (var registration in registrations)
        {
            if (registration.Pipeline == pipeline)
            {
                filtered.Add(registration);
            }
        }

        return new HandlerLookupIndex(filtered.ToImmutable());
    }

    /// <summary>
    ///     Reports message types of the supplied kind that lack a main handler.
    /// </summary>
    /// <param name="context">The compilation analysis context.</param>
    /// <param name="handlerIndex">The concrete handler lookup index for the pipeline.</param>
    /// <param name="openGenericHandlers">The discovered open generic main handler type definitions.</param>
    /// <param name="messages">The message type collector for the kind.</param>
    /// <remarks>
    ///     Only messages declared in the analyzed assembly are candidates, while handlers from eligible referenced
    ///     assemblies still satisfy coverage. A message whose assembly carries
    ///     <c>[assembly: MessageContractsRegisteredIn("X")]</c> for another assembly is skipped here; the named
    ///     compilation reports the referenced messages it does not handle at its first location. A handler that lives
    ///     in a dependent project is compiled separately and stays invisible here; co-locate the handler with the
    ///     message or suppress the diagnostic.
    /// </remarks>
    private static void ReportMissingHandlers(
        CompilationAnalysisContext context,
        HandlerLookupIndex handlerIndex,
        ImmutableArray<INamedTypeSymbol> openGenericHandlers,
        MessageTypeCollector messages)
    {
        foreach (var query in messages.ToMessageTypes())
        {
            context.CancellationToken.ThrowIfCancellationRequested();

            if (ContractRegistrationAnalysis.IsRegisteredInAnotherAssembly(query.MessageType, context.Compilation))
            {
                continue;
            }

            if (MessageAnalysis.HasMainHandler(
                    query.MessageType,
                    handlerIndex,
                    openGenericHandlers,
                    context.Compilation))
            {
                continue;
            }

            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.MissingQueryHandler,
                LiteBusSymbols.GetDiagnosticLocation(context.Compilation, query.Location),
                HandlerAnalysis.GetMessageTypeDisplay(query.MessageType)));
        }
    }

    /// <summary>
    ///     Reports referenced message types of one query kind that name the analyzed compilation and lack a main handler.
    /// </summary>
    /// <param name="context">The compilation analysis context.</param>
    /// <param name="referencedIndex">The shared referenced assembly index.</param>
    /// <param name="handlerIndex">The concrete handler lookup index for the pipeline.</param>
    /// <param name="openGenericHandlers">The discovered open generic main handler type definitions.</param>
    /// <param name="kind">The message kind to collect from referenced assemblies.</param>
    /// <remarks>
    ///     Candidates come from the shared referenced assembly index and are filtered to assemblies that name the
    ///     analyzed compilation. A message type declared in a referenced assembly has no source location in the
    ///     analyzed compilation, so the diagnostic is reported at the first location of the analyzed compilation.
    /// </remarks>
    private static void ReportMissingReferencedHandlers(
        CompilationAnalysisContext context,
        ReferencedAssemblyIndex referencedIndex,
        HandlerLookupIndex handlerIndex,
        ImmutableArray<INamedTypeSymbol> openGenericHandlers,
        MessageKind kind)
    {
        var referencedMessages = referencedIndex.MessagesFor(kind);

        if (referencedMessages.IsEmpty)
        {
            return;
        }

        Location? location = null;
        IAssemblySymbol? lastAssembly = null;
        var isRegisteredInCurrent = false;

        foreach (var query in referencedMessages)
        {
            context.CancellationToken.ThrowIfCancellationRequested();

            var containingAssembly = query.ContainingAssembly;

            if (!SymbolEqualityComparer.Default.Equals(containingAssembly, lastAssembly))
            {
                lastAssembly = containingAssembly;
                isRegisteredInCurrent = ContractRegistrationAnalysis.IsRegisteredInCurrentAssembly(
                    containingAssembly,
                    context.Compilation);
            }

            if (!isRegisteredInCurrent)
            {
                continue;
            }

            if (MessageAnalysis.HasMainHandler(query, handlerIndex, openGenericHandlers, context.Compilation))
            {
                continue;
            }

            location ??= HandlerCoverageAnalysis.GetFirstCompilationLocation(context.Compilation);

            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.MissingQueryHandler,
                location,
                HandlerAnalysis.GetMessageTypeDisplay(query)));
        }
    }
}
