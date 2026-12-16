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
///     The invoked member name is read from syntax before any semantic binding. Only an invocation whose name is
///     <c>EnableInboxProcessor</c> or <c>EnableOutboxProcessor</c> binds a symbol, so unrelated invocations in a
///     compilation pay one string comparison instead of a semantic model lookup.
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
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
    }

    /// <summary>
    ///     Reports processor enablement that omits dispatcher registration in the same configuration scope.
    /// </summary>
    /// <param name="context">The syntax node analysis context.</param>
    /// <remarks>
    ///     The invoked name is checked from syntax first. A name that is neither processor enablement name returns
    ///     before <see cref="ModuleConfigurationAnalysis.IsProcessorEnablement" /> binds the invocation.
    /// </remarks>
    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        if (context.Node is not InvocationExpressionSyntax invocation)
        {
            return;
        }

        var invokedName = GetInvokedName(invocation.Expression);
        var isInboxName = invokedName == "EnableInboxProcessor";
        var isOutboxName = invokedName == "EnableOutboxProcessor";

        if (!isInboxName && !isOutboxName)
        {
            return;
        }

        var isInbox = isInboxName &&
                      ModuleConfigurationAnalysis.IsProcessorEnablement(invocation, context.SemanticModel, true);

        var isOutbox = !isInbox && isOutboxName &&
                       ModuleConfigurationAnalysis.IsProcessorEnablement(invocation, context.SemanticModel, false);

        if (!isInbox && !isOutbox)
        {
            return;
        }

        if (ModuleConfigurationAnalysis.HasDispatcherConfigurationInScope(
                invocation,
                context.SemanticModel,
                context.Compilation))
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

    /// <summary>
    ///     Gets the invoked member name without binding, unwrapping redundant syntax.
    /// </summary>
    /// <param name="expression">The invoked expression.</param>
    /// <returns>The member name, or <see langword="null" /> when the expression cannot name a member call.</returns>
    private static string? GetInvokedName(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess.Name.Identifier.Text,
            MemberBindingExpressionSyntax memberBinding => memberBinding.Name.Identifier.Text,
            IdentifierNameSyntax identifier => identifier.Identifier.Text,
            GenericNameSyntax generic => generic.Identifier.Text,
            _ => null
        };
    }
}
