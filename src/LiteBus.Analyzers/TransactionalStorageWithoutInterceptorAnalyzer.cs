using System.Collections.Immutable;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports transactional EF storage configuration that omits the save-changes interceptor.
/// </summary>
/// <remarks>
///     Registration is gated at compilation start on the Entity Framework Core inbox and outbox storage builder
///     symbols resolved once through <see cref="LiteBusCompilationCache" />, so a compilation that references
///     neither builder registers no per-invocation work.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TransactionalStorageWithoutInterceptorAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.TransactionalStorageWithoutInterceptor];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(RegisterTransactionalStorageAnalysis);
    }

    /// <summary>
    ///     Registers the per-invocation analysis when the compilation references an EF Core storage module builder.
    /// </summary>
    /// <param name="context">The compilation start analysis context.</param>
    private static void RegisterTransactionalStorageAnalysis(CompilationStartAnalysisContext context)
    {
        var symbols = LiteBusCompilationCache.Get(context.Compilation).Symbols;

        if (symbols.EfCoreInboxStorageModuleBuilder is null && symbols.EfCoreOutboxStorageModuleBuilder is null)
        {
            return;
        }

        context.RegisterSyntaxNodeAction(
            nodeContext => AnalyzeInvocation(nodeContext, symbols),
            SyntaxKind.InvocationExpression);
    }

    /// <summary>
    ///     Reports transactional EF storage configuration that omits the save-changes interceptor.
    /// </summary>
    /// <param name="context">The syntax node analysis context.</param>
    /// <param name="symbols">The well-known symbols resolved once for the compilation.</param>
    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context, LiteBusKnownSymbols symbols)
    {
        if (context.Node is not InvocationExpressionSyntax invocation)
        {
            return;
        }

        if (ModuleConfigurationAnalysis.GetInvokedMethodName(invocation) != "EnforceTransactionalSetup")
        {
            return;
        }

        if (!ModuleConfigurationAnalysis.IsTransactionalStorageEnforcement(invocation, context.SemanticModel, symbols))
        {
            return;
        }

        if (ModuleConfigurationAnalysis.HasSaveChangesInterceptorInScope(invocation, context.SemanticModel, symbols))
        {
            return;
        }

        var method = context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol as IMethodSymbol;

        var axis = ModuleConfigurationAnalysis.IsEfCoreInboxStorageBuilder(method?.ContainingType, symbols)
            ? "Inbox EF Core storage configuration"
            : "Outbox EF Core storage configuration";

        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.TransactionalStorageWithoutInterceptor,
            invocation.GetLocation(),
            axis));
    }
}
