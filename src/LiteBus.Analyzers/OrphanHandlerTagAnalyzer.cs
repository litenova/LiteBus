using System;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports handler tags that are not referenced by command or event mediation filters in the compilation.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OrphanHandlerTagAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.OrphanHandlerTag];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(AnalyzeCompilationStart);
    }

    private static void AnalyzeCompilationStart(CompilationStartAnalysisContext context)
    {
        var knownSymbols = LiteBusCompilationCache.Get(context.Compilation).Symbols;

        if (knownSymbols.HandlerTagAttribute is null || !knownSymbols.HasAnyHandlerInterface)
        {
            return;
        }

        var tagCollector = new TagReferenceCollector();
        var occurrences = new ConcurrentDictionary<INamedTypeSymbol, TagHandlerOccurrence>(SymbolEqualityComparer.Default);

        context.RegisterSyntaxNodeAction(
            nodeContext => AnalyzeAssignment(nodeContext, tagCollector),
            SyntaxKind.SimpleAssignmentExpression,
            SyntaxKind.AddAssignmentExpression,
            SyntaxKind.SubtractAssignmentExpression,
            SyntaxKind.MultiplyAssignmentExpression,
            SyntaxKind.DivideAssignmentExpression,
            SyntaxKind.ModuloAssignmentExpression,
            SyntaxKind.AndAssignmentExpression,
            SyntaxKind.ExclusiveOrAssignmentExpression,
            SyntaxKind.OrAssignmentExpression,
            SyntaxKind.LeftShiftAssignmentExpression,
            SyntaxKind.RightShiftAssignmentExpression,
            SyntaxKind.UnsignedRightShiftAssignmentExpression,
            SyntaxKind.CoalesceAssignmentExpression);

        context.RegisterSyntaxNodeAction(
            nodeContext => AnalyzeObjectCreation(nodeContext, tagCollector),
            SyntaxKind.ObjectCreationExpression,
            SyntaxKind.ImplicitObjectCreationExpression);

        context.RegisterSyntaxNodeAction(
            nodeContext => AnalyzeInvocation(nodeContext, tagCollector),
            SyntaxKind.InvocationExpression);

        context.RegisterSyntaxNodeAction(
            nodeContext => AnalyzeHandlerDeclaration(nodeContext, knownSymbols, occurrences),
            SyntaxKind.ClassDeclaration,
            SyntaxKind.StructDeclaration,
            SyntaxKind.RecordDeclaration,
            SyntaxKind.RecordStructDeclaration);

        context.RegisterCompilationEndAction(
            endContext => AnalyzeCompilationEnd(endContext, tagCollector, occurrences));
    }

    private static void AnalyzeAssignment(SyntaxNodeAnalysisContext context, TagReferenceCollector tags)
    {
        TagReferenceAnalysis.CollectTagsFromAssignment(
            (AssignmentExpressionSyntax) context.Node,
            context.SemanticModel,
            tags,
            context.CancellationToken);
    }

    private static void AnalyzeObjectCreation(SyntaxNodeAnalysisContext context, TagReferenceCollector tags)
    {
        TagReferenceAnalysis.CollectTagsFromObjectCreation(
            (BaseObjectCreationExpressionSyntax) context.Node,
            context.SemanticModel,
            tags,
            context.CancellationToken);
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context, TagReferenceCollector tags)
    {
        TagReferenceAnalysis.CollectTagsFromInvocation(
            (InvocationExpressionSyntax) context.Node,
            context.SemanticModel,
            tags,
            context.CancellationToken);
    }

    /// <summary>
    ///     Records the handler tags declared on one type declaration node.
    /// </summary>
    /// <param name="context">The syntax node analysis context.</param>
    /// <param name="knownSymbols">The pre-resolved compilation symbol table.</param>
    /// <param name="occurrences">The handler occurrences to populate, deduplicated by symbol.</param>
    /// <remarks>
    ///     Occurrences are keyed by symbol rather than by declaration node, so a partial handler with two
    ///     declarations reports once, at its first location.
    /// </remarks>
    private static void AnalyzeHandlerDeclaration(
        SyntaxNodeAnalysisContext context,
        LiteBusKnownSymbols knownSymbols,
        ConcurrentDictionary<INamedTypeSymbol, TagHandlerOccurrence> occurrences)
    {
        if (context.Node is not TypeDeclarationSyntax declaration)
        {
            return;
        }

        if (declaration.AttributeLists.Count == 0)
        {
            return;
        }

        if (context.SemanticModel.GetDeclaredSymbol(declaration, context.CancellationToken) is not INamedTypeSymbol symbol)
        {
            return;
        }

        if (!HasHandlerTagAttribute(symbol))
        {
            return;
        }

        if (!HandlerAnalysis.IsHandlerType(symbol, knownSymbols))
        {
            return;
        }

        var location = LiteBusSymbols.GetDiagnosticLocation(
            context.Compilation,
            symbol.Locations.FirstOrDefault(candidate => candidate.IsInSource) ??
            symbol.Locations.FirstOrDefault() ??
            Location.None);

        var tags = GetHandlerTags(symbol);

        if (tags.Length == 0)
        {
            return;
        }

        occurrences.TryAdd(symbol, new TagHandlerOccurrence(symbol.Name, location, tags));
    }

    private static void AnalyzeCompilationEnd(
        CompilationAnalysisContext context,
        TagReferenceCollector tags,
        ConcurrentDictionary<INamedTypeSymbol, TagHandlerOccurrence> occurrences)
    {
        if (occurrences.IsEmpty)
        {
            return;
        }

        // Node actions run concurrently, so order occurrences the way source order presents them:
        // by file path, then by span start, then by handler name.
        var ordered = occurrences.Values
            .OrderBy(occurrence => occurrence.Location.SourceTree?.FilePath ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(occurrence => occurrence.Location.SourceSpan.Start)
            .ThenBy(occurrence => occurrence.HandlerName, StringComparer.Ordinal)
            .ToList();

        foreach (var occurrence in ordered)
        {
            foreach (var tag in occurrence.Tags)
            {
                if (!tags.Contains(tag))
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        DiagnosticDescriptors.OrphanHandlerTag,
                        occurrence.Location,
                        occurrence.HandlerName,
                        tag));
                }
            }
        }
    }

    private static bool HasHandlerTagAttribute(INamedTypeSymbol symbol)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            if (IsHandlerTagAttribute(attribute.AttributeClass))
            {
                return true;
            }
        }

        return false;
    }

    private static ImmutableArray<string> GetHandlerTags(INamedTypeSymbol symbol)
    {
        var builder = ImmutableArray.CreateBuilder<string>();

        foreach (var attribute in symbol.GetAttributes())
        {
            if (!IsHandlerTagAttribute(attribute.AttributeClass))
            {
                continue;
            }

            foreach (var argument in attribute.ConstructorArguments)
            {
                if (argument is { Kind: TypedConstantKind.Primitive, Value: string tag })
                {
                    builder.Add(tag);
                }
            }

            if (attribute.ConstructorArguments.Length == 1
                && attribute.ConstructorArguments[0] is { Kind: TypedConstantKind.Array, Values: { Length: > 0 } values })
            {
                foreach (var value in values)
                {
                    if (value.Value is string tag)
                    {
                        builder.Add(tag);
                    }
                }
            }
        }

        return builder.ToImmutable();
    }

    private static bool IsHandlerTagAttribute(INamedTypeSymbol? attributeClass)
    {
        while (attributeClass is not null)
        {
            if (attributeClass.Name is "HandlerTagAttribute" or "HandlerTagsAttribute")
            {
                return true;
            }

            attributeClass = attributeClass.BaseType;
        }

        return false;
    }
}
