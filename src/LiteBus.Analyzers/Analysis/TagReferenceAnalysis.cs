using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Semantic helpers for command, query, and event mediation tag references.
/// </summary>
internal static class TagReferenceAnalysis
{
    private const string CommandRoutingSettingsMetadataName = "LiteBus.Commands.Abstractions.CommandRoutingSettings";

    private const string QueryRoutingSettingsMetadataName = "LiteBus.Queries.Abstractions.QueryRoutingSettings";

    private const string EventRoutingSettingsMetadataName = "LiteBus.Events.Abstractions.EventRoutingSettings";

    private static readonly HashSet<string> TagExtensionMethodNames = new(StringComparer.Ordinal)
    {
        "SendAsync",
        "QueryAsync",
        "PublishAsync",
        "StreamAsync"
    };

    internal static void CollectTagsFromAssignment(
        AssignmentExpressionSyntax assignment,
        SemanticModel semanticModel,
        TagReferenceCollector tags,
        CancellationToken cancellationToken = default)
    {
        if (assignment.Left is not MemberAccessExpressionSyntax)
        {
            return;
        }

        var cache = LiteBusCompilationCache.Get(semanticModel.Compilation);

        if (!IsMediationTagsAssignment(assignment, semanticModel, cache, cancellationToken))
        {
            return;
        }

        CollectStringLiterals(assignment.Right, semanticModel, tags, cancellationToken);
    }

    /// <summary>
    ///     Collects referenced tags from one object creation node with a <c>Tags</c> initializer entry.
    /// </summary>
    /// <param name="objectCreation">The object creation expression syntax.</param>
    /// <param name="semanticModel">The semantic model for the containing tree.</param>
    /// <param name="tags">The tag collection to populate.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <remarks>
    ///     The base creation syntax covers both explicit <c>new T { ... }</c> and target-typed <c>new() { ... }</c>
    ///     initializers, including the <c>new(args) { ... }</c> form, which the semantic model types the same way.
    /// </remarks>
    internal static void CollectTagsFromObjectCreation(
        BaseObjectCreationExpressionSyntax objectCreation,
        SemanticModel semanticModel,
        TagReferenceCollector tags,
        CancellationToken cancellationToken = default)
    {
        if (objectCreation.Initializer is null)
        {
            return;
        }

        var candidates = new List<AssignmentExpressionSyntax>();

        foreach (var expression in objectCreation.Initializer.Expressions)
        {
            if (expression is AssignmentExpressionSyntax memberAssignment &&
                memberAssignment.Left is IdentifierNameSyntax identifier &&
                identifier.Identifier.Text == "Tags")
            {
                candidates.Add(memberAssignment);
            }
        }

        if (candidates.Count == 0)
        {
            return;
        }

        var typeInfo = semanticModel.GetTypeInfo(objectCreation, cancellationToken);
        var cache = LiteBusCompilationCache.Get(semanticModel.Compilation);

        if (typeInfo.Type is not INamedTypeSymbol namedType ||
            !IsMediationTagsContainerType(namedType, cache))
        {
            return;
        }

        foreach (var candidate in candidates)
        {
            CollectStringLiterals(candidate.Right, semanticModel, tags, cancellationToken);
        }
    }

    internal static void CollectTagsFromInvocation(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        TagReferenceCollector tags,
        CancellationToken cancellationToken = default)
    {
        if (invocation.Expression is not MemberAccessExpressionSyntax memberAccess ||
            !TagExtensionMethodNames.Contains(memberAccess.Name.Identifier.Text))
        {
            return;
        }

        CollectTagFromMediatorExtensionInvocation(invocation, semanticModel, tags, cancellationToken);
    }

    private static void CollectTagFromMediatorExtensionInvocation(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        TagReferenceCollector tags,
        CancellationToken cancellationToken)
    {
        var cache = LiteBusCompilationCache.Get(semanticModel.Compilation);

        if (TryCollectTagFromOperation(invocation, semanticModel, tags, cache, cancellationToken))
        {
            return;
        }

        CollectTagFromSymbolFallback(invocation, semanticModel, tags, cache, cancellationToken);
    }

    private static bool TryCollectTagFromOperation(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        TagReferenceCollector tags,
        LiteBusCompilationCache cache,
        CancellationToken cancellationToken)
    {
        if (semanticModel.GetOperation(invocation, cancellationToken) is not IInvocationOperation operation)
        {
            return false;
        }

        var unreduced = operation.TargetMethod.ReducedFrom ?? operation.TargetMethod;

        if (!unreduced.IsExtensionMethod || !IsTagExtensionMethod(unreduced, cache))
        {
            return true;
        }

        foreach (var argument in operation.Arguments)
        {
            if (argument.Parameter is not null &&
                argument.Parameter.Type.SpecialType == SpecialType.System_String &&
                argument.Parameter.Name.Equals("tag", StringComparison.Ordinal) &&
                argument.Value.Syntax is ExpressionSyntax tagExpression)
            {
                CollectStringLiterals(tagExpression, semanticModel, tags, cancellationToken);
                break;
            }
        }

        return true;
    }

    private static void CollectTagFromSymbolFallback(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        TagReferenceCollector tags,
        LiteBusCompilationCache cache,
        CancellationToken cancellationToken)
    {
        if (semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol methodSymbol)
        {
            return;
        }

        var unreduced = methodSymbol.ReducedFrom ?? methodSymbol;

        if (!unreduced.IsExtensionMethod || !IsTagExtensionMethod(unreduced, cache))
        {
            return;
        }

        var parameters = methodSymbol.Parameters;

        for (var index = 0; index < parameters.Length && index < invocation.ArgumentList.Arguments.Count; index++)
        {
            var parameter = parameters[index];

            if (parameter.Type.SpecialType == SpecialType.System_String &&
                parameter.Name.Equals("tag", StringComparison.Ordinal))
            {
                CollectStringLiterals(
                    invocation.ArgumentList.Arguments[index].Expression,
                    semanticModel,
                    tags,
                    cancellationToken);
                return;
            }
        }
    }

    /// <summary>
    ///     Determines whether the extension method carries a mediator tag argument.
    /// </summary>
    /// <param name="methodSymbol">The unreduced extension method symbol.</param>
    /// <param name="cache">The shared per-compilation cache.</param>
    /// <returns><see langword="true" /> when the method is a recognized mediator tag extension.</returns>
    /// <remarks>
    ///     The first parameter type is compared against the cached mediator contracts. The name and namespace
    ///     fallback keeps tag collection working when a test compilation declares its own mediator interface
    ///     under the LiteBus contract names.
    /// </remarks>
    private static bool IsTagExtensionMethod(IMethodSymbol methodSymbol, LiteBusCompilationCache cache)
    {
        if (methodSymbol.ContainingType.Name is
            "CommandMediatorExtensions" or
            "QueryMediatorExtensions" or
            "EventMediatorExtensions")
        {
            return true;
        }

        if (methodSymbol.Parameters.Length == 0 ||
            methodSymbol.Parameters[0].Type.OriginalDefinition is not INamedTypeSymbol firstParameterType)
        {
            return false;
        }

        var symbols = cache.Symbols;

        if ((symbols.ICommandMediator is not null &&
                SymbolEqualityComparer.Default.Equals(firstParameterType, symbols.ICommandMediator)) ||
            (symbols.IQueryMediator is not null &&
                SymbolEqualityComparer.Default.Equals(firstParameterType, symbols.IQueryMediator)) ||
            (symbols.IEventMediator is not null &&
                SymbolEqualityComparer.Default.Equals(firstParameterType, symbols.IEventMediator)))
        {
            return true;
        }

        return HasFullyQualifiedName(firstParameterType, "ICommandMediator", "LiteBus", "Commands", "Abstractions") ||
               HasFullyQualifiedName(firstParameterType, "IQueryMediator", "LiteBus", "Queries", "Abstractions") ||
               HasFullyQualifiedName(firstParameterType, "IEventMediator", "LiteBus", "Events", "Abstractions");
    }

    private static bool IsCachedType(INamedTypeSymbol type, LiteBusCompilationCache cache, string metadataName)
    {
        var cached = cache.GetTypeByMetadataName(metadataName);
        return cached is not null && SymbolEqualityComparer.Default.Equals(type, cached);
    }

    /// <summary>
    ///     Determines whether a type carries the supplied simple name in the supplied namespace.
    /// </summary>
    /// <param name="type">The type symbol to inspect.</param>
    /// <param name="expectedName">The expected simple type name.</param>
    /// <param name="expectedNamespaceParts">The expected namespace segments, outermost first.</param>
    /// <returns><see langword="true" /> when the type has the expected fully qualified name.</returns>
    /// <remarks>
    ///     This fallback matches types declared under the LiteBus contract names in a test compilation, where the
    ///     cached contract symbol belongs to the referenced assembly and never equals the declared type.
    /// </remarks>
    private static bool HasFullyQualifiedName(
        INamedTypeSymbol type,
        string expectedName,
        params string[] expectedNamespaceParts)
    {
        if (!string.Equals(type.Name, expectedName, StringComparison.Ordinal))
        {
            return false;
        }

        var currentNamespace = type.ContainingNamespace;

        for (var index = expectedNamespaceParts.Length - 1; index >= 0; index--)
        {
            if (currentNamespace is null ||
                currentNamespace.IsGlobalNamespace ||
                !string.Equals(currentNamespace.Name, expectedNamespaceParts[index], StringComparison.Ordinal))
            {
                return false;
            }

            currentNamespace = currentNamespace.ContainingNamespace;
        }

        return currentNamespace is not null && currentNamespace.IsGlobalNamespace;
    }

    private static bool IsMediationTagsAssignment(
        AssignmentExpressionSyntax assignment,
        SemanticModel semanticModel,
        LiteBusCompilationCache cache,
        CancellationToken cancellationToken)
    {
        if (assignment.Left is not MemberAccessExpressionSyntax memberAccess ||
            memberAccess.Name.Identifier.Text != "Tags")
        {
            return false;
        }

        var symbol = semanticModel.GetSymbolInfo(memberAccess.Name, cancellationToken).Symbol as IPropertySymbol;

        return symbol is not null && IsMediationTagsProperty(symbol, cache);
    }

    private static bool IsMediationTagsProperty(IPropertySymbol property, LiteBusCompilationCache cache)
    {
        if (property.Name != "Tags")
        {
            return false;
        }

        return IsMediationTagsContainerType(property.ContainingType, cache);
    }

    /// <summary>
    ///     Determines whether the type owns a mediation tag collection property.
    /// </summary>
    /// <param name="type">The type symbol to inspect.</param>
    /// <param name="cache">The shared per-compilation cache.</param>
    /// <returns><see langword="true" /> when the type stores mediation tags.</returns>
    /// <remarks>
    ///     The cached contract symbols decide for referenced types. The name and namespace fallback keeps the
    ///     check working when a test compilation declares a routing settings type under the LiteBus contract
    ///     names instead of referencing the contract assembly.
    /// </remarks>
    private static bool IsMediationTagsContainerType(INamedTypeSymbol type, LiteBusCompilationCache cache)
    {
        if (IsCachedType(type, cache, CommandRoutingSettingsMetadataName) ||
            IsCachedType(type, cache, QueryRoutingSettingsMetadataName) ||
            IsCachedType(type, cache, EventRoutingSettingsMetadataName))
        {
            return true;
        }

        return HasFullyQualifiedName(type, "CommandRoutingSettings", "LiteBus", "Commands", "Abstractions") ||
               HasFullyQualifiedName(type, "QueryRoutingSettings", "LiteBus", "Queries", "Abstractions") ||
               HasFullyQualifiedName(type, "EventRoutingSettings", "LiteBus", "Events", "Abstractions");
    }

    private static void CollectStringLiterals(
        ExpressionSyntax expression,
        SemanticModel semanticModel,
        TagReferenceCollector tags,
        CancellationToken cancellationToken)
    {
        foreach (var node in expression.DescendantNodesAndSelf())
        {
            cancellationToken.ThrowIfCancellationRequested();

            switch (node)
            {
                case LiteralExpressionSyntax literal when literal.Token.Value is string value:
                    tags.Add(value);
                    break;
                case IdentifierNameSyntax identifier:
                    AddConstantString(identifier, semanticModel, tags, cancellationToken);
                    break;
                case MemberAccessExpressionSyntax memberAccess:
                    AddConstantString(memberAccess, semanticModel, tags, cancellationToken);
                    break;
            }
        }
    }

    private static void AddConstantString(
        ExpressionSyntax expression,
        SemanticModel semanticModel,
        TagReferenceCollector tags,
        CancellationToken cancellationToken)
    {
        var constant = semanticModel.GetConstantValue(expression, cancellationToken);

        if (constant.HasValue && constant.Value is string value)
        {
            tags.Add(value);
        }
    }
}
