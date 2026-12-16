using System.Collections.Immutable;
using System.Linq;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports unsupported open generic handler shapes.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UnsupportedOpenGenericHandlerAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.UnsupportedOpenGenericHandler];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(RegisterHandlerAnalysis);
    }

    /// <summary>
    ///     Registers the per-type and <c>typeof</c> analyses when the compilation references a handler contract.
    /// </summary>
    /// <param name="context">The compilation start analysis context.</param>
    private static void RegisterHandlerAnalysis(CompilationStartAnalysisContext context)
    {
        var knownSymbols = LiteBusCompilationCache.Get(context.Compilation).Symbols;

        if (!knownSymbols.HasAnyHandlerInterface)
        {
            return;
        }

        context.RegisterSymbolAction(
            symbolContext => AnalyzeNamedType(symbolContext, knownSymbols),
            SymbolKind.NamedType);
        context.RegisterSyntaxNodeAction(
            nodeContext => AnalyzeTypeOfExpression(nodeContext, knownSymbols),
            SyntaxKind.TypeOfExpression);
    }

    /// <summary>
    ///     Reports unsupported open generic handler type declarations.
    /// </summary>
    /// <param name="context">The symbol analysis context.</param>
    /// <param name="knownSymbols">The pre-resolved compilation symbol table.</param>
    private static void AnalyzeNamedType(SymbolAnalysisContext context, LiteBusKnownSymbols knownSymbols)
    {
        if (context.Symbol is not INamedTypeSymbol handlerType)
        {
            return;
        }

        if (!handlerType.IsGenericType)
        {
            return;
        }

        if (!HandlerAnalysis.IsHandlerType(handlerType, knownSymbols) ||
            !IsUnsupportedOpenGenericHandler(handlerType, knownSymbols))
        {
            return;
        }

        var openDefinition = HandlerAnalysis.IsGenericTypeDefinition(handlerType)
            ? handlerType
            : handlerType.OriginalDefinition;

        var location = LiteBusSymbols.GetDiagnosticLocation(
            context.Compilation,
            handlerType.Locations.FirstOrDefault(candidate => candidate.IsInSource) ??
            handlerType.Locations.FirstOrDefault() ??
            Location.None);

        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.UnsupportedOpenGenericHandler,
            location,
            openDefinition.Name,
            openDefinition.TypeParameters.Length));
    }

    /// <summary>
    ///     Reports unsupported open generic handler registrations through <c>typeof</c> expressions.
    /// </summary>
    /// <param name="context">The syntax node analysis context.</param>
    /// <param name="knownSymbols">The pre-resolved compilation symbol table.</param>
    private static void AnalyzeTypeOfExpression(SyntaxNodeAnalysisContext context, LiteBusKnownSymbols knownSymbols)
    {
        if (context.Node is not TypeOfExpressionSyntax typeOfExpression)
        {
            return;
        }

        if (!ContainsGenericNameSyntax(typeOfExpression.Type))
        {
            return;
        }

        var typeInfo = context.SemanticModel.GetTypeInfo(typeOfExpression.Type, context.CancellationToken);

        if (typeInfo.Type is not INamedTypeSymbol handlerType)
        {
            return;
        }

        var openDefinition = HandlerAnalysis.IsGenericTypeDefinition(handlerType)
            ? handlerType
            : handlerType.OriginalDefinition;

        if (!openDefinition.IsGenericType ||
            !HandlerAnalysis.IsHandlerType(openDefinition, knownSymbols) ||
            !IsUnsupportedOpenGenericHandler(openDefinition, knownSymbols))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.UnsupportedOpenGenericHandler,
            typeOfExpression.GetLocation(),
            openDefinition.Name,
            openDefinition.TypeParameters.Length));
    }

    /// <summary>
    ///     Determines whether the handler type is an unsupported open generic handler shape.
    /// </summary>
    /// <param name="handlerType">The handler type symbol.</param>
    /// <param name="knownSymbols">The pre-resolved compilation symbol table.</param>
    /// <returns><see langword="true" /> when the open generic shape is unsupported; otherwise, <see langword="false" />.</returns>
    /// <remarks>
    ///     This mirrors <see cref="HandlerAnalysis.IsUnsupportedOpenGenericHandler" />
    ///     but takes the shared <see cref="LiteBusKnownSymbols" /> directly, so per-candidate analysis does not resolve
    ///     compilation symbols again.
    /// </remarks>
    private static bool IsUnsupportedOpenGenericHandler(INamedTypeSymbol handlerType, LiteBusKnownSymbols knownSymbols)
    {
        if (!handlerType.IsGenericType)
        {
            return false;
        }

        var openDefinition = HandlerAnalysis.IsGenericTypeDefinition(handlerType)
            ? handlerType
            : handlerType.OriginalDefinition;

        if (!HandlerAnalysis.UsesBareMessageTypeParameter(openDefinition, knownSymbols))
        {
            return false;
        }

        return openDefinition.TypeParameters.Length switch
        {
            1 => false,

            // Two parameters are closable only when the handler implements a contract taking both, in which case the
            // second binds to the result type the message declares. A second parameter the handler invented, a
            // TContext or a TStore, has nothing to bind to.
            2 => !HandlerAnalysis.BindsBothParametersToATypedContract(openDefinition, knownSymbols),
            _ => true
        };
    }

    /// <summary>
    ///     Determines whether a type syntax is, or contains, a generic name syntax node.
    /// </summary>
    /// <param name="type">The type syntax to inspect.</param>
    /// <returns><see langword="true" /> when the type syntax is or contains a <see cref="GenericNameSyntax" />; otherwise, <see langword="false" />.</returns>
    private static bool ContainsGenericNameSyntax(TypeSyntax type)
    {
        if (type is GenericNameSyntax)
        {
            return true;
        }

        foreach (var descendant in type.DescendantNodes())
        {
            if (descendant is GenericNameSyntax)
            {
                return true;
            }
        }

        return false;
    }
}
