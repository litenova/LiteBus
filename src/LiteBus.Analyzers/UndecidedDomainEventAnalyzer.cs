using System;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports domain event types with no outbox decision while required decisions are on.
/// </summary>
/// <remarks>
///     <para>
///         Collected domain events are plain objects with no required marker, so a compilation cannot enumerate every
///         type a harvester might drain. This rule reads the event shape the outbox stages as domain events:
///         concrete <c>IEvent</c> implementations. A matching event is reported when the compilation calls
///         <c>OutboxModuleBuilder.RequireDomainEventDecision()</c> and the event has no <c>IgnoreDomainEvent</c>,
///         <c>TranslateDomainEvent</c>, <c>StageDomainEvent</c>, or <c>PublishDomainEventInProcess</c> call, no
///         <c>IDomainEventTranslator</c> implementation, and no <c>IEventHandler</c> or <c>IProjection</c>
///         implementation. Plain-object events keep their run-time coverage: the staging handler still throws for
///         them before the commit.
///     </para>
///     <para>
///         A handler or a projection implementation counts as a subscription without checking its registration call,
///         the same evidence the subscribed staging rule relies on. A translator scan naming another assembly cannot
///         be verified from this compilation, so only translator implementations visible here silence the rule.
///     </para>
///     <para>
///         Set <c>litebus_require_domain_event_decision = true</c> in <c>.editorconfig</c> to report this rule in a
///         domain assembly whose composition root, and its <c>RequireDomainEventDecision()</c> call, live in another
///         assembly. The option is the build-time opt-in for that split, mirroring
///         <c>litebus_forbid_nested_commands</c>: an analyzer cannot see a composition call made in another
///         compilation, so the option pairs the build check with the runtime guarantee. When the option is present
///         for a syntax tree it decides reporting for that tree, ahead of the global option and ahead of the
///         in-compilation <c>RequireDomainEventDecision()</c> call. When it is absent everywhere, the call decides,
///         as it did before the option existed.
///     </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UndecidedDomainEventAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    ///     The <c>.editorconfig</c> key that reports undecided domain events in this compilation.
    /// </summary>
    internal const string RequireDomainEventDecisionOption = "litebus_require_domain_event_decision";

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.UndecidedDomainEvent];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(AnalyzeCompilationStart);
    }

    /// <summary>
    ///     Gathers domain event subjects, decisions, and subscriptions for one compilation.
    /// </summary>
    /// <param name="context">The compilation start analysis context.</param>
    private static void AnalyzeCompilationStart(CompilationStartAnalysisContext context)
    {
        var state = new CompilationState(LiteBusCompilationCache.Get(context.Compilation));

        if (!state.HasEventMarker)
        {
            return;
        }

        context.RegisterSyntaxNodeAction(
            nodeContext => AnalyzeInvocation(nodeContext, state),
            SyntaxKind.InvocationExpression);

        context.RegisterSyntaxNodeAction(
            nodeContext => AnalyzeTypeDeclaration(nodeContext, state),
            SyntaxKind.ClassDeclaration,
            SyntaxKind.StructDeclaration,
            SyntaxKind.RecordDeclaration,
            SyntaxKind.RecordStructDeclaration);

        context.RegisterCompilationEndAction(
            endContext => AnalyzeCompilationEnd(endContext, state));
    }

    /// <summary>
    ///     Records required decisions and explicit per-type decisions performed by one invocation node.
    /// </summary>
    /// <param name="context">The syntax node analysis context.</param>
    /// <param name="state">The per-compilation decision and subscription facts.</param>
    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context, CompilationState state)
    {
        if (context.Node is not InvocationExpressionSyntax invocation)
        {
            return;
        }

        if (ModuleConfigurationAnalysis.GetInvokedMethodName(invocation) is not (
                "RequireDomainEventDecision"
                or "IgnoreDomainEvent"
                or "TranslateDomainEvent"
                or "StageDomainEvent"
                or "PublishDomainEventInProcess"))
        {
            return;
        }

        if (context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not IMethodSymbol method ||
            !IsOutboxBuilderMethod(method, state.OutboxModuleBuilder))
        {
            return;
        }

        if (string.Equals(method.Name, "RequireDomainEventDecision", StringComparison.Ordinal))
        {
            Interlocked.Increment(ref state.RequireFound);
            return;
        }

        if (method.Name is "IgnoreDomainEvent" or "TranslateDomainEvent" or "StageDomainEvent" or "PublishDomainEventInProcess" &&
            method.TypeArguments.Length > 0)
        {
            state.Decided.TryAdd(method.TypeArguments[0], 0);
        }
    }

    /// <summary>
    ///     Determines whether the invoked method runs on the outbox module builder.
    /// </summary>
    /// <param name="method">The invoked method symbol.</param>
    /// <param name="builder">The outbox module builder symbol, when the compilation references it.</param>
    /// <returns><see langword="true" /> when the method runs on the outbox module builder; otherwise, <see langword="false" />.</returns>
    private static bool IsOutboxBuilderMethod(IMethodSymbol method, INamedTypeSymbol? builder)
    {
        return builder is not null &&
               method.ContainingType is not null &&
               SymbolEqualityComparer.Default.Equals(method.ContainingType.OriginalDefinition, builder);
    }

    /// <summary>
    ///     Records one declared type as an event subject, a subscription, or a translator decision.
    /// </summary>
    /// <param name="context">The syntax node analysis context.</param>
    /// <param name="state">The per-compilation decision and subscription facts.</param>
    /// <remarks>
    ///     One entry is recorded per declaration node; the compilation-end action deduplicates by symbol so a partial
    ///     type with two declarations reports once, at its first location.
    /// </remarks>
    private static void AnalyzeTypeDeclaration(SyntaxNodeAnalysisContext context, CompilationState state)
    {
        if (context.Node is not TypeDeclarationSyntax declaration)
        {
            return;
        }

        if (declaration.BaseList is null)
        {
            return;
        }

        if (context.SemanticModel.GetDeclaredSymbol(declaration, context.CancellationToken) is not INamedTypeSymbol symbol)
        {
            return;
        }

        CollectInterfaceFacts(symbol, state);

        if (symbol.TypeKind == TypeKind.Interface ||
            symbol.IsAbstract ||
            HandlerAnalysis.IsGenericTypeDefinition(symbol) ||
            !ImplementsEvent(symbol, state.DomainEvent))
        {
            return;
        }

        state.Candidates.Add(symbol);
    }

    /// <summary>
    ///     Records the subscription and translator facts declared by one type's implemented interfaces.
    /// </summary>
    /// <param name="symbol">The declared type symbol.</param>
    /// <param name="state">The per-compilation decision and subscription facts.</param>
    /// <remarks>
    ///     Only concrete declarations contribute subscriptions: an abstract handler cannot be constructed, and an open
    ///     generic shape cannot name the closed event it would subscribe. Translator implementations always count,
    ///     because a translator type is concrete by the time the outbox registers it.
    /// </remarks>
    private static void CollectInterfaceFacts(INamedTypeSymbol symbol, CompilationState state)
    {
        var contributesSubscription = symbol.TypeKind != TypeKind.Interface &&
            !symbol.IsAbstract &&
            !HandlerAnalysis.IsGenericTypeDefinition(symbol);

        foreach (var contract in symbol.AllInterfaces)
        {
            var definition = contract.OriginalDefinition;

            if (state.EventHandler is not null &&
                contributesSubscription &&
                SymbolEqualityComparer.Default.Equals(definition, state.EventHandler) &&
                contract is INamedTypeSymbol handler &&
                handler.TypeArguments.Length > 0 &&
                !ContainsTypeParameter(handler.TypeArguments[0]))
            {
                state.Subscribed.TryAdd(handler.TypeArguments[0], 0);
                continue;
            }

            if (contributesSubscription &&
                state.IsProjectionContract(definition) &&
                contract is INamedTypeSymbol projection &&
                projection.TypeArguments.Length > 2 &&
                !ContainsTypeParameter(projection.TypeArguments[2]))
            {
                state.Subscribed.TryAdd(projection.TypeArguments[2], 0);
                continue;
            }

            if (state.Translator is not null &&
                SymbolEqualityComparer.Default.Equals(definition, state.Translator) &&
                contract is INamedTypeSymbol translator &&
                translator.TypeArguments.Length > 0 &&
                !ContainsTypeParameter(translator.TypeArguments[0]))
            {
                state.Decided.TryAdd(translator.TypeArguments[0], 0);
            }
        }
    }

    /// <summary>
    ///     Determines whether the type implements the domain event marker of this rule.
    /// </summary>
    /// <param name="symbol">The declared type symbol.</param>
    /// <param name="domainEvent">The event symbol, when the compilation references it.</param>
    /// <returns><see langword="true" /> when the type implements the event; otherwise, <see langword="false" />.</returns>
    private static bool ImplementsEvent(INamedTypeSymbol symbol, INamedTypeSymbol? domainEvent)
    {
        if (domainEvent is null)
        {
            return false;
        }

        foreach (var contract in symbol.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, domainEvent))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether the type names a type parameter anywhere in its shape.
    /// </summary>
    /// <param name="type">The candidate event type symbol.</param>
    /// <returns><see langword="true" /> when the type is or contains a type parameter; otherwise, <see langword="false" />.</returns>
    private static bool ContainsTypeParameter(ITypeSymbol type)
    {
        if (type is ITypeParameterSymbol)
        {
            return true;
        }

        if (type is INamedTypeSymbol named)
        {
            foreach (var argument in named.TypeArguments)
            {
                if (ContainsTypeParameter(argument))
                {
                    return true;
                }
            }
        }

        if (type is IArrayTypeSymbol array)
        {
            return ContainsTypeParameter(array.ElementType);
        }

        return false;
    }

    /// <summary>
    ///     Reports declared domain event types with no outbox decision while required decisions are on.
    /// </summary>
    /// <param name="context">The compilation analysis context.</param>
    /// <param name="state">The per-compilation decision and subscription facts.</param>
    private static void AnalyzeCompilationEnd(CompilationAnalysisContext context, CompilationState state)
    {
        if (state.Candidates.IsEmpty)
        {
            return;
        }

        var order = CompilationEndOrdering.GetSyntaxTreeOrder(context.Compilation);

        var ordered = state.Candidates
            .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default)
            .Select(symbol => (Symbol: symbol, Location: symbol.Locations.FirstOrDefault() ?? Location.None))
            .OrderBy(entry => CompilationEndOrdering.GetOrderKey(entry.Location, order)?.TreeIndex ?? int.MaxValue)
            .ThenBy(entry => CompilationEndOrdering.GetOrderKey(entry.Location, order)?.SpanStart ?? int.MaxValue)
            .ThenBy(entry => LiteBusSymbols.GetMetadataName(entry.Symbol), StringComparer.Ordinal)
            .ToList();

        foreach (var (symbol, location) in ordered)
        {
            context.CancellationToken.ThrowIfCancellationRequested();

            if (state.Decided.ContainsKey(symbol) ||
                state.Subscribed.ContainsKey(symbol) ||
                !ShouldReport(context, state, location))
            {
                continue;
            }

            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.UndecidedDomainEvent,
                location,
                ContractRegistrationAnalysis.GetClosedRegistrationTypeDisplay(symbol)));
        }
    }

    /// <summary>
    ///     Determines whether an undecided domain event is reported in this compilation.
    /// </summary>
    /// <param name="context">The compilation analysis context.</param>
    /// <param name="state">The per-compilation decision and subscription facts.</param>
    /// <param name="location">The candidate declaration location.</param>
    /// <returns><see langword="true" /> when the candidate is reported; otherwise, <see langword="false" />.</returns>
    /// <remarks>
    ///     Both the per-tree <c>.editorconfig</c> entry and the global options are read, the same two sources
    ///     <c>NestedMediationInCommandHandlerAnalyzer</c> reads for <c>litebus_forbid_nested_commands</c>. The
    ///     per-tree value wins when present, so one file can leave a project-wide setting. A present option decides
    ///     ahead of the in-compilation <c>RequireDomainEventDecision()</c> call; when no option is present, the call
    ///     decides, so a domain assembly that opts in from <c>.editorconfig</c> is checked even though its
    ///     composition root lives in another assembly.
    /// </remarks>
    private static bool ShouldReport(CompilationAnalysisContext context, CompilationState state, Location location)
    {
        var provider = context.Options.AnalyzerConfigOptionsProvider;

        if (location.SourceTree is not null &&
            provider.GetOptions(location.SourceTree).TryGetValue(RequireDomainEventDecisionOption, out var treeValue) &&
            treeValue is not null)
        {
            return IsEnabledOptionValue(treeValue);
        }

        if (provider.GlobalOptions.TryGetValue(RequireDomainEventDecisionOption, out var globalValue) &&
            globalValue is not null)
        {
            return IsEnabledOptionValue(globalValue);
        }

        return state.RequireFound > 0;
    }

    /// <summary>
    ///     Determines whether a configured option value enables reporting.
    /// </summary>
    /// <param name="value">The raw configuration value.</param>
    /// <returns><see langword="true" /> when the value is <c>true</c>, ignoring case and surrounding whitespace; otherwise, <see langword="false" />.</returns>
    private static bool IsEnabledOptionValue(string value)
    {
        return string.Equals(value.Trim(), "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     The per-compilation decision and subscription facts one analyzer pass collects.
    /// </summary>
    private sealed class CompilationState
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="CompilationState" /> class.
        /// </summary>
        /// <param name="cache">The shared compilation cache for the compilation being analyzed.</param>
        internal CompilationState(LiteBusCompilationCache cache)
        {
            var knownSymbols = cache.Symbols;
            OutboxModuleBuilder = knownSymbols.OutboxModuleBuilder;
            EventHandler = knownSymbols.IEventHandler;
            Projection = cache.GetTypeByMetadataName("LiteBus.Projections.Abstractions.IProjection`3");
            StatefulProjection = cache.GetTypeByMetadataName("LiteBus.Projections.Abstractions.IStatefulProjection`3");
            EnrichedProjection = cache.GetTypeByMetadataName("LiteBus.Projections.Abstractions.IEnrichedProjection`4");
            EnrichedStatefulProjection = cache.GetTypeByMetadataName("LiteBus.Projections.Abstractions.IEnrichedStatefulProjection`4");
            Translator = knownSymbols.IDomainEventTranslator;
            DomainEvent = knownSymbols.IEvent;
        }

        /// <summary>
        ///     The outbox module builder symbol, when the compilation references it.
        /// </summary>
        internal readonly INamedTypeSymbol? OutboxModuleBuilder;

        /// <summary>
        ///     The event handler symbol, when the compilation references it.
        /// </summary>
        internal readonly INamedTypeSymbol? EventHandler;

        /// <summary>
        ///     The stateless projection symbol, when the compilation references it.
        /// </summary>
        internal readonly INamedTypeSymbol? Projection;

        /// <summary>
        ///     The stateful projection symbol, when the compilation references it.
        /// </summary>
        internal readonly INamedTypeSymbol? StatefulProjection;

        /// <summary>
        ///     The enriched stateless projection symbol, when the compilation references it.
        /// </summary>
        internal readonly INamedTypeSymbol? EnrichedProjection;

        /// <summary>
        ///     The enriched stateful projection symbol, when the compilation references it.
        /// </summary>
        internal readonly INamedTypeSymbol? EnrichedStatefulProjection;

        /// <summary>
        ///     Determines whether an open generic interface definition is one of the four LiteBus projection contracts.
        /// </summary>
        /// <param name="definition">The open generic interface definition to test.</param>
        /// <returns><see langword="true" /> when the definition is a projection contract; otherwise, <see langword="false" />.</returns>
        internal bool IsProjectionContract(ITypeSymbol definition)
        {
            return (Projection is not null && SymbolEqualityComparer.Default.Equals(definition, Projection)) ||
                   (StatefulProjection is not null && SymbolEqualityComparer.Default.Equals(definition, StatefulProjection)) ||
                   (EnrichedProjection is not null && SymbolEqualityComparer.Default.Equals(definition, EnrichedProjection)) ||
                   (EnrichedStatefulProjection is not null && SymbolEqualityComparer.Default.Equals(definition, EnrichedStatefulProjection));
        }

        /// <summary>
        ///     The domain event translator symbol, when the compilation references it.
        /// </summary>
        internal readonly INamedTypeSymbol? Translator;

        /// <summary>
        ///     The event symbol this rule reads as the domain event shape.
        /// </summary>
        internal readonly INamedTypeSymbol? DomainEvent;

        /// <summary>
        ///     Whether the compilation references the event shape this rule reports.
        /// </summary>
        internal bool HasEventMarker => DomainEvent is not null;

        /// <summary>
        ///     The event types with an explicit decision or a translator implementation.
        /// </summary>
        internal readonly ConcurrentDictionary<ITypeSymbol, byte> Decided = new(SymbolEqualityComparer.Default);

        /// <summary>
        ///     The event types with a handler or a projection implementation.
        /// </summary>
        internal readonly ConcurrentDictionary<ITypeSymbol, byte> Subscribed = new(SymbolEqualityComparer.Default);

        /// <summary>
        ///     The declared event subjects, one entry per declaration node.
        /// </summary>
        internal readonly ConcurrentBag<INamedTypeSymbol> Candidates = new();

        /// <summary>
        ///     The number of required-decision invocations observed in the compilation.
        /// </summary>
        internal int RequireFound;
    }
}
