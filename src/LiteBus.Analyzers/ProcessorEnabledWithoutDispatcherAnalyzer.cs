using System.Collections.Immutable;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports inbox or outbox module configuration that enables a processor without registering a dispatcher.
/// </summary>
/// <remarks>
///     Registration is gated at compilation start on the inbox and outbox module builder symbols resolved once
///     through <see cref="LiteBusCompilationCache" />, so a compilation that references neither builder registers no
///     per-invocation work. The invoked member name is then read from syntax before any semantic binding. Only an
///     invocation whose name is <c>EnableInboxProcessor</c> or <c>EnableOutboxProcessor</c> binds a symbol, so
///     unrelated invocations in a compilation pay one string comparison instead of a semantic model lookup.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ProcessorEnabledWithoutDispatcherAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.ProcessorEnabledWithoutDispatcher];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(RegisterProcessorAnalysis);
    }

    /// <summary>
    ///     Registers the per-invocation analysis when the compilation references an inbox or outbox module builder.
    /// </summary>
    /// <param name="context">The compilation start analysis context.</param>
    private static void RegisterProcessorAnalysis(CompilationStartAnalysisContext context)
    {
        var symbols = LiteBusCompilationCache.Get(context.Compilation).Symbols;

        if (symbols.InboxModuleBuilder is null && symbols.OutboxModuleBuilder is null)
        {
            return;
        }

        context.RegisterSyntaxNodeAction(
            nodeContext => AnalyzeInvocation(nodeContext, symbols),
            SyntaxKind.InvocationExpression);
    }

    /// <summary>
    ///     Reports processor enablement that omits dispatcher registration in the same configuration scope.
    /// </summary>
    /// <param name="context">The syntax node analysis context.</param>
    /// <param name="symbols">The well-known symbols resolved once for the compilation.</param>
    /// <remarks>
    ///     The invoked name is checked from syntax first. A name that is neither processor enablement name returns
    ///     before the processor enablement check in <c>ModuleConfigurationAnalysis</c> binds the invocation.
    /// </remarks>
    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context, LiteBusKnownSymbols symbols)
    {
        if (context.Node is not InvocationExpressionSyntax invocation)
        {
            return;
        }

        var invokedName = ModuleConfigurationAnalysis.GetInvokedMethodName(invocation);
        var isInboxName = invokedName == "EnableInboxProcessor";
        var isOutboxName = invokedName == "EnableOutboxProcessor";

        if (!isInboxName && !isOutboxName)
        {
            return;
        }

        var isInbox = isInboxName &&
                      ModuleConfigurationAnalysis.IsProcessorEnablement(invocation, context.SemanticModel, true, symbols);

        var isOutbox = !isInbox && isOutboxName &&
                       ModuleConfigurationAnalysis.IsProcessorEnablement(invocation, context.SemanticModel, false, symbols);

        if (!isInbox && !isOutbox)
        {
            return;
        }

        if (ModuleConfigurationAnalysis.HasDispatcherConfigurationInScope(invocation, context.SemanticModel, symbols))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.ProcessorEnabledWithoutDispatcher,
            invocation.GetLocation(),
            isInbox ? "Inbox module configuration" : "Outbox module configuration",
            isInbox ? "Inbox" : "Outbox",
            "UseInProcessDispatch"));
    }
}
