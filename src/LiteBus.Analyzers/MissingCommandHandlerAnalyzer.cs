using System.Collections.Immutable;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports command types that have no main command handler in the compilation.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MissingCommandHandlerAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.MissingCommandHandler];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(AnalyzeCompilationStart);
    }

    /// <summary>
    ///     Gathers handler registrations and command types for one compilation.
    /// </summary>
    /// <param name="context">The compilation start analysis context.</param>
    private static void AnalyzeCompilationStart(CompilationStartAnalysisContext context)
    {
        var cache = LiteBusCompilationCache.Get(context.Compilation);
        var symbols = cache.Symbols;

        if (symbols.ICommand is null && symbols.ICommandWithResult is null)
        {
            return;
        }

        var typeCache = new LiteBusTypeCache(context.Compilation);
        var handlers = new HandlerRegistrationCollector(typeCache);
        var commands = new MessageTypeCollector(typeCache, MessageKind.Command);

        context.RegisterSymbolAction(
            symbolContext => AnalyzeSymbol(symbolContext, handlers, commands),
            SymbolKind.NamedType);

        context.RegisterCompilationEndAction(
            endContext => AnalyzeCompilationEnd(endContext, cache, handlers, commands));
    }

    /// <summary>
    ///     Adds the handler and command facts declared on one type symbol.
    /// </summary>
    /// <param name="context">The symbol analysis context.</param>
    /// <param name="handlers">The handler registration collector.</param>
    /// <param name="commands">The command type collector.</param>
    private static void AnalyzeSymbol(
        SymbolAnalysisContext context,
        HandlerRegistrationCollector handlers,
        MessageTypeCollector commands)
    {
        if (context.Symbol is INamedTypeSymbol symbol)
        {
            handlers.Add(symbol);
            commands.Add(symbol);
        }
    }

    /// <summary>
    ///     Reports command types without a main handler within a compilation.
    /// </summary>
    /// <param name="context">The compilation analysis context.</param>
    /// <param name="cache">The shared per-compilation cache.</param>
    /// <param name="handlers">The handler registration collector.</param>
    /// <param name="commands">The command type collector.</param>
    /// <remarks>
    ///     Only commands declared in the analyzed assembly are candidates, while handlers from eligible referenced
    ///     assemblies still satisfy coverage. A command whose assembly carries
    ///     <c>[assembly: MessageContractsRegisteredIn("X")]</c> for another assembly is skipped here; the named
    ///     compilation reports the referenced commands it does not handle at its first location. A handler that lives
    ///     in a dependent project is compiled separately and stays invisible here; co-locate the handler with the
    ///     command or suppress the diagnostic.
    /// </remarks>
    private static void AnalyzeCompilationEnd(
        CompilationAnalysisContext context,
        LiteBusCompilationCache cache,
        HandlerRegistrationCollector handlers,
        MessageTypeCollector commands)
    {
        var handlerIndex = BuildHandlerIndex(
            handlers.ToRegistrations(context.CancellationToken),
            "command");
        var openGenericHandlers = commands.ToOpenGenericMainHandlers(context.CancellationToken);
        var referencedIndex = cache.GetReferencedAssemblyIndex(context.CancellationToken);

        foreach (var command in commands.ToMessageTypes())
        {
            context.CancellationToken.ThrowIfCancellationRequested();

            if (ContractRegistrationAnalysis.IsRegisteredInAnotherAssembly(command.MessageType, context.Compilation))
            {
                continue;
            }

            if (MessageAnalysis.HasMainHandler(
                    command.MessageType,
                    handlerIndex,
                    openGenericHandlers,
                    context.Compilation))
            {
                continue;
            }

            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.MissingCommandHandler,
                LiteBusSymbols.GetDiagnosticLocation(context.Compilation, command.Location),
                HandlerAnalysis.GetMessageTypeDisplay(command.MessageType)));
        }

        ReportMissingReferencedHandlers(context, referencedIndex, handlerIndex, openGenericHandlers);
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
    ///     Reports referenced command types that name the analyzed compilation and lack a main handler.
    /// </summary>
    /// <param name="context">The compilation analysis context.</param>
    /// <param name="referencedIndex">The shared referenced assembly index.</param>
    /// <param name="handlerIndex">The concrete command handler lookup index.</param>
    /// <param name="openGenericHandlers">The discovered open generic main handler type definitions.</param>
    /// <remarks>
    ///     Candidates come from the shared referenced assembly index and are filtered to assemblies that name the
    ///     analyzed compilation. A command declared in a referenced assembly has no source location in the analyzed
    ///     compilation, so the diagnostic is reported at the first location of the analyzed compilation.
    /// </remarks>
    private static void ReportMissingReferencedHandlers(
        CompilationAnalysisContext context,
        ReferencedAssemblyIndex referencedIndex,
        HandlerLookupIndex handlerIndex,
        ImmutableArray<INamedTypeSymbol> openGenericHandlers)
    {
        var referencedMessages = referencedIndex.MessagesFor(MessageKind.Command);

        if (referencedMessages.IsEmpty)
        {
            return;
        }

        Location? location = null;
        IAssemblySymbol? lastAssembly = null;
        var isRegisteredInCurrent = false;

        foreach (var command in referencedMessages)
        {
            context.CancellationToken.ThrowIfCancellationRequested();

            var containingAssembly = command.ContainingAssembly;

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

            if (MessageAnalysis.HasMainHandler(command, handlerIndex, openGenericHandlers, context.Compilation))
            {
                continue;
            }

            location ??= HandlerCoverageAnalysis.GetFirstCompilationLocation(context.Compilation);

            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.MissingCommandHandler,
                location,
                HandlerAnalysis.GetMessageTypeDisplay(command)));
        }
    }
}
