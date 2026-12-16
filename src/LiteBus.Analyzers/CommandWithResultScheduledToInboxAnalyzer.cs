using System.Collections.Generic;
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
///     Reports commands with result types stored through the inbox API.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CommandWithResultScheduledToInboxAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.CommandWithResultScheduledToInbox];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(AnalyzeCompilationStart);
    }

    /// <summary>
    ///     Registers inbox write analysis when the compilation references the inbox and command contracts.
    /// </summary>
    /// <param name="context">The compilation start analysis context.</param>
    private static void AnalyzeCompilationStart(CompilationStartAnalysisContext context)
    {
        var knownSymbols = LiteBusCompilationCache.Get(context.Compilation).Symbols;

        if (knownSymbols.ICommandWithResult is null ||
            (knownSymbols.IInbox is null &&
             knownSymbols.ITransactionalInbox is null &&
             knownSymbols.ITransactionalInboxGeneric is null &&
             knownSymbols.IInboxStore is null))
        {
            return;
        }

        context.RegisterSyntaxNodeAction(
            nodeContext => AnalyzeInvocation(nodeContext, knownSymbols),
            SyntaxKind.InvocationExpression);
    }

    /// <summary>
    ///     Reports inbox writes that use commands with result types.
    /// </summary>
    /// <param name="context">The syntax node analysis context.</param>
    /// <param name="knownSymbols">The cached well-known symbols for this compilation.</param>
    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context, LiteBusKnownSymbols knownSymbols)
    {
        if (context.Node is not InvocationExpressionSyntax invocation)
        {
            return;
        }

        if (ModuleConfigurationAnalysis.GetInvokedMethodName(invocation) is not ("AcceptAsync" or "AcceptBatchAsync"))
        {
            return;
        }

        var symbol = context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol as IMethodSymbol;

        if (symbol is null ||
            !IsInboxWriteMethod(symbol) ||
            !IsInboxAcceptMethod(symbol, knownSymbols))
        {
            return;
        }

        if (symbol.Name == "AcceptBatchAsync")
        {
            foreach (var batchMessage in GetBatchMessageTypes(
                         symbol,
                         invocation,
                         context.SemanticModel,
                         knownSymbols,
                         context.CancellationToken))
            {
                ReportWhenCommandHasResult(
                    context,
                    batchMessage.MessageType,
                    batchMessage.Location,
                    knownSymbols);
            }

            return;
        }

        var messageType = GetMessageType(symbol, invocation, context.SemanticModel, knownSymbols);

        if (messageType is null)
        {
            return;
        }

        ReportWhenCommandHasResult(context, messageType, invocation.GetLocation(), knownSymbols);
    }

    /// <summary>
    ///     Reports LB1004 when the message type implements <c>ICommand&lt;TResult&gt;</c>.
    /// </summary>
    /// <param name="context">The syntax node analysis context.</param>
    /// <param name="messageType">The message type symbol.</param>
    /// <param name="location">The diagnostic location.</param>
    /// <param name="knownSymbols">The cached well-known symbols for this compilation.</param>
    private static void ReportWhenCommandHasResult(
        SyntaxNodeAnalysisContext context,
        ITypeSymbol messageType,
        Location location,
        LiteBusKnownSymbols knownSymbols)
    {
        var resultType = GetCommandResultType(messageType, knownSymbols);

        if (resultType is null)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.CommandWithResultScheduledToInbox,
            location,
            ContractRegistrationAnalysis.GetClosedRegistrationTypeDisplay(messageType),
            resultType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
    }

    /// <summary>
    ///     Determines whether the invoked method writes commands into the inbox.
    /// </summary>
    /// <param name="method">The invoked method symbol.</param>
    /// <returns><see langword="true" /> when the method accepts inbox messages.</returns>
    private static bool IsInboxWriteMethod(IMethodSymbol method)
    {
        return method.Name is "AcceptAsync" or "AcceptBatchAsync";
    }

    /// <summary>
    ///     Determines whether the method symbol is an inbox acceptance API on
    ///     <c>LiteBus.Inbox.Abstractions.IInbox</c>, <c>ITransactionalInbox</c>, or
    ///     <c>ITransactionalInbox{TContext}</c>.
    /// </summary>
    /// <param name="method">The invoked method symbol.</param>
    /// <param name="knownSymbols">The cached well-known symbols for this compilation.</param>
    /// <returns><see langword="true" /> when the method accepts messages into the inbox; otherwise, <see langword="false" />.</returns>
    private static bool IsInboxAcceptMethod(IMethodSymbol method, LiteBusKnownSymbols knownSymbols)
    {
        var inboxInterface = knownSymbols.IInbox;
        var transactionalInboxInterface = knownSymbols.ITransactionalInbox;
        var genericTransactionalInboxInterface = knownSymbols.ITransactionalInboxGeneric;

        if (method.ContainingType is null)
        {
            return false;
        }

        if (inboxInterface is not null &&
            (SymbolEqualityComparer.Default.Equals(method.ContainingType, inboxInterface) ||
             method.ContainingType.AllInterfaces.Any(candidate =>
                 SymbolEqualityComparer.Default.Equals(candidate, inboxInterface))))
        {
            return true;
        }

        if (transactionalInboxInterface is not null &&
            (SymbolEqualityComparer.Default.Equals(method.ContainingType, transactionalInboxInterface) ||
             method.ContainingType.AllInterfaces.Any(candidate =>
                 SymbolEqualityComparer.Default.Equals(candidate, transactionalInboxInterface))))
        {
            return true;
        }

        return genericTransactionalInboxInterface is not null &&
               (MatchesOriginalDefinition(method.ContainingType, genericTransactionalInboxInterface) ||
                method.ContainingType.AllInterfaces.Any(candidate =>
                    MatchesOriginalDefinition(candidate, genericTransactionalInboxInterface)));
    }

    /// <summary>
    ///     Determines whether the candidate type closes the expected open generic interface.
    /// </summary>
    /// <param name="candidate">The candidate type symbol.</param>
    /// <param name="openGeneric">The open generic interface symbol.</param>
    /// <returns><see langword="true" /> when the original definitions match; otherwise, <see langword="false" />.</returns>
    private static bool MatchesOriginalDefinition(ITypeSymbol candidate, INamedTypeSymbol openGeneric)
    {
        return SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, openGeneric);
    }

    /// <summary>
    ///     Gets the message type passed to inbox acceptance APIs.
    /// </summary>
    /// <param name="method">The invoked method symbol.</param>
    /// <param name="invocation">The invocation syntax.</param>
    /// <param name="semanticModel">The semantic model.</param>
    /// <param name="knownSymbols">The cached well-known symbols for this compilation.</param>
    /// <returns>The message type symbol, if resolved.</returns>
    private static ITypeSymbol? GetMessageType(
        IMethodSymbol method,
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        LiteBusKnownSymbols knownSymbols)
    {
        if (method.TypeArguments.Length > 0)
        {
            return method.TypeArguments[0];
        }

        if (method.Parameters.Length == 0 ||
            GetBoundArgumentExpression(method, invocation, method.Parameters[0].Name) is not { } itemExpression)
        {
            return null;
        }

        return GetMessageTypeFromAcceptItem(itemExpression, semanticModel, knownSymbols);
    }

    /// <summary>
    ///     Gets the argument expression bound to one parameter of an invocation.
    /// </summary>
    /// <param name="method">The invoked method symbol.</param>
    /// <param name="invocation">The invocation syntax.</param>
    /// <param name="parameterName">The bound parameter name.</param>
    /// <returns>The bound argument expression, if present.</returns>
    /// <remarks>
    ///     Arguments are matched to parameters by name when a name is present and by position otherwise, so a call
    ///     that reorders named arguments still resolves to the item argument rather than to the token.
    /// </remarks>
    private static ExpressionSyntax? GetBoundArgumentExpression(
        IMethodSymbol method,
        InvocationExpressionSyntax invocation,
        string parameterName)
    {
        var positionalIndex = 0;

        foreach (var argument in invocation.ArgumentList.Arguments)
        {
            if (argument.NameColon is not null)
            {
                if (argument.NameColon.Name.Identifier.ValueText == parameterName)
                {
                    return argument.Expression;
                }

                continue;
            }

            if (positionalIndex < method.Parameters.Length &&
                method.Parameters[positionalIndex].Name == parameterName)
            {
                return argument.Expression;
            }

            positionalIndex++;
        }

        return null;
    }

    /// <summary>
    ///     Gets message types and diagnostic locations from inbox batch acceptance calls.
    /// </summary>
    /// <param name="method">The invoked method symbol.</param>
    /// <param name="invocation">The invocation syntax.</param>
    /// <param name="semanticModel">The semantic model.</param>
    /// <param name="knownSymbols">The cached well-known symbols for this compilation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The batch message types paired with diagnostic locations.</returns>
    /// <remarks>
    ///     Only batches whose elements are visible at the call site are inspected. A batch that arrives as a method
    ///     result, a parameter, or a field is statically opaque: its element type is always
    ///     <c>InboxAcceptItem</c>, so no static recovery exists and the call stays silent.
    /// </remarks>
    private static ImmutableArray<(ITypeSymbol MessageType, Location Location)> GetBatchMessageTypes(
        IMethodSymbol method,
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        LiteBusKnownSymbols knownSymbols,
        CancellationToken cancellationToken)
    {
        if (method.Parameters.Length == 0 ||
            GetBoundArgumentExpression(method, invocation, method.Parameters[0].Name) is not { } batchArgument)
        {
            return ImmutableArray<(ITypeSymbol MessageType, Location Location)>.Empty;
        }

        var builder = ImmutableArray.CreateBuilder<(ITypeSymbol MessageType, Location Location)>();

        foreach (var element in GetCollectionElementExpressions(
                     batchArgument,
                     semanticModel,
                     cancellationToken))
        {
            var messageType = GetMessageTypeFromAcceptItem(element, semanticModel, knownSymbols);

            if (messageType is null)
            {
                continue;
            }

            builder.Add((messageType, element.GetLocation()));
        }

        return builder.ToImmutable();
    }

    /// <summary>
    ///     Gets element expressions from array, collection, or list initialization syntax.
    /// </summary>
    /// <param name="expression">The batch argument expression.</param>
    /// <param name="semanticModel">The semantic model used to resolve local symbols.</param>
    /// <param name="cancellationToken">The cancellation token for syntax resolution.</param>
    /// <returns>The element expressions contained in the batch argument.</returns>
    private static IEnumerable<ExpressionSyntax> GetCollectionElementExpressions(
        ExpressionSyntax expression,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        return GetCollectionElementExpressions(
            expression,
            semanticModel,
            new HashSet<SyntaxNode>(),
            cancellationToken);
    }

    /// <summary>
    ///     Gets collection elements recursively, following local initializers and collection spreads.
    /// </summary>
    /// <param name="expression">The collection expression to inspect.</param>
    /// <param name="semanticModel">The semantic model used to resolve local symbols.</param>
    /// <param name="visited">The syntax nodes already followed while resolving local initializers.</param>
    /// <param name="cancellationToken">The cancellation token for syntax resolution.</param>
    /// <returns>The concrete element expressions that can be resolved at the invocation site.</returns>
    private static IEnumerable<ExpressionSyntax> GetCollectionElementExpressions(
        ExpressionSyntax expression,
        SemanticModel semanticModel,
        ISet<SyntaxNode> visited,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!visited.Add(expression))
        {
            yield break;
        }

        switch (expression)
        {
            case ImplicitArrayCreationExpressionSyntax { Initializer: not null } implicitArray:
                foreach (var element in implicitArray.Initializer.Expressions)
                {
                    yield return element;
                }

                yield break;
            case ArrayCreationExpressionSyntax { Initializer: not null } arrayCreation:
                foreach (var element in arrayCreation.Initializer.Expressions)
                {
                    yield return element;
                }

                yield break;
            case ObjectCreationExpressionSyntax { Initializer: not null } objectCreation:
                foreach (var element in objectCreation.Initializer.Expressions)
                {
                    yield return element;
                }

                yield break;
            case ImplicitObjectCreationExpressionSyntax { Initializer: not null } implicitObjectCreation:
                foreach (var element in implicitObjectCreation.Initializer.Expressions)
                {
                    yield return element;
                }

                yield break;
            case CollectionExpressionSyntax collectionExpression:
                foreach (var element in collectionExpression.Elements)
                {
                    if (element is ExpressionElementSyntax expressionElement)
                    {
                        yield return expressionElement.Expression;
                        continue;
                    }

                    if (element is SpreadElementSyntax spreadElement)
                    {
                        foreach (var spreadExpression in GetCollectionElementExpressions(
                                     spreadElement.Expression,
                                     semanticModel,
                                     visited,
                                     cancellationToken))
                        {
                            yield return spreadExpression;
                        }
                    }
                }

                yield break;
            case ParenthesizedExpressionSyntax parenthesizedExpression:
                foreach (var element in GetCollectionElementExpressions(
                             parenthesizedExpression.Expression,
                             semanticModel,
                             visited,
                             cancellationToken))
                {
                    yield return element;
                }

                yield break;
            case CastExpressionSyntax castExpression:
                foreach (var element in GetCollectionElementExpressions(
                             castExpression.Expression,
                             semanticModel,
                             visited,
                             cancellationToken))
                {
                    yield return element;
                }

                yield break;
            case IdentifierNameSyntax identifierName
                when semanticModel.GetSymbolInfo(identifierName, cancellationToken).Symbol is ILocalSymbol local:
                foreach (var syntaxReference in local.DeclaringSyntaxReferences)
                {
                    if (syntaxReference.GetSyntax(cancellationToken) is not VariableDeclaratorSyntax
                        {
                            Initializer.Value: { } initializer
                        })
                    {
                        continue;
                    }

                    foreach (var element in GetCollectionElementExpressions(
                                 initializer,
                                 semanticModel,
                                 visited,
                                 cancellationToken))
                    {
                        yield return element;
                    }
                }

                yield break;
        }
    }

    /// <summary>
    ///     Gets the message type from an inbox acceptance item expression.
    /// </summary>
    /// <param name="expression">The acceptance item expression.</param>
    /// <param name="semanticModel">The semantic model.</param>
    /// <param name="knownSymbols">The cached well-known symbols for this compilation.</param>
    /// <returns>The message type symbol, if resolved.</returns>
    /// <remarks>
    ///     Untyped <c>InboxAcceptItem</c> values resolve through the <c>MessageType</c> assignment when one names a
    ///     type through <c>typeof</c>, and through the <c>Message</c> property assignment otherwise, mirroring the
    ///     runtime contract lookup.
    /// </remarks>
    private static ITypeSymbol? GetMessageTypeFromAcceptItem(
        ExpressionSyntax expression,
        SemanticModel semanticModel,
        LiteBusKnownSymbols knownSymbols)
    {
        if (expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "From" } } fromInvocation &&
            semanticModel.GetSymbolInfo(fromInvocation).Symbol is IMethodSymbol fromMethod)
        {
            if (fromMethod.TypeArguments.Length > 0)
            {
                return fromMethod.TypeArguments[0];
            }

            if (GetFromMessageTypeArgument(fromMethod, fromInvocation, semanticModel, knownSymbols) is { } declaredType)
            {
                return declaredType;
            }

            if (fromMethod.Parameters.Length > 0 &&
                GetBoundArgumentExpression(fromMethod, fromInvocation, fromMethod.Parameters[0].Name) is { } messageExpression)
            {
                return semanticModel.GetTypeInfo(messageExpression).Type;
            }
        }

        if (GetMessageTypeFromItemInitializer(expression, semanticModel) is { } initializerType)
        {
            return initializerType;
        }

        var expressionType = semanticModel.GetTypeInfo(expression).Type;

        if (expressionType is INamedTypeSymbol { IsGenericType: true, Name: "InboxAcceptItem", TypeArguments.Length: > 0 } namedType)
        {
            return namedType.TypeArguments[0];
        }

        return expressionType;
    }

    /// <summary>
    ///     Reads the message type from the <c>messageType</c> argument of an <c>InboxAcceptItem.From</c> call.
    /// </summary>
    /// <param name="method">The invoked <c>From</c> method symbol.</param>
    /// <param name="invocation">The invocation syntax.</param>
    /// <param name="semanticModel">The semantic model.</param>
    /// <param name="knownSymbols">The cached well-known symbols for this compilation.</param>
    /// <returns>The declared message type, when the call passes one through <c>typeof</c>.</returns>
    private static ITypeSymbol? GetFromMessageTypeArgument(
        IMethodSymbol method,
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        LiteBusKnownSymbols knownSymbols)
    {
        var parameter = method.Parameters.FirstOrDefault(candidate => candidate.Name == "messageType");

        if (parameter is null ||
            !SymbolEqualityComparer.Default.Equals(parameter.Type, knownSymbols.SystemType))
        {
            return null;
        }

        if (GetBoundArgumentExpression(method, invocation, "messageType") is not TypeOfExpressionSyntax typeOf)
        {
            return null;
        }

        return semanticModel.GetTypeInfo(typeOf.Type).Type;
    }

    /// <summary>
    ///     Reads the message type from an untyped acceptance item initializer.
    /// </summary>
    /// <param name="expression">The acceptance item expression.</param>
    /// <param name="semanticModel">The semantic model.</param>
    /// <returns>The message type symbol, if resolved.</returns>
    /// <remarks>
    ///     A <c>MessageType = typeof(X)</c> assignment wins over the <c>Message</c> assignment, mirroring the runtime
    ///     contract lookup, which uses <c>MessageType</c> when supplied.
    /// </remarks>
    private static ITypeSymbol? GetMessageTypeFromItemInitializer(
        ExpressionSyntax expression,
        SemanticModel semanticModel)
    {
        InitializerExpressionSyntax? initializer = expression switch
        {
            ObjectCreationExpressionSyntax objectCreation => objectCreation.Initializer,
            ImplicitObjectCreationExpressionSyntax implicitCreation => implicitCreation.Initializer,
            _ => null,
        };

        if (initializer is null)
        {
            return null;
        }

        foreach (var item in initializer.Expressions)
        {
            if (item is AssignmentExpressionSyntax assignment &&
                assignment.Left is IdentifierNameSyntax { Identifier.ValueText: "MessageType" } &&
                assignment.Right is TypeOfExpressionSyntax messageTypeOf &&
                semanticModel.GetTypeInfo(messageTypeOf.Type).Type is { } declaredType)
            {
                return declaredType;
            }
        }

        foreach (var item in initializer.Expressions)
        {
            if (item is AssignmentExpressionSyntax assignment &&
                assignment.Left is IdentifierNameSyntax { Identifier.ValueText: "Message" } &&
                semanticModel.GetTypeInfo(assignment.Right).Type is { } messageType)
            {
                return messageType;
            }
        }

        return null;
    }

    /// <summary>
    ///     Gets the result type when the message implements <c>ICommand&lt;TResult&gt;</c>.
    /// </summary>
    /// <param name="messageType">The message type symbol.</param>
    /// <param name="knownSymbols">The cached well-known symbols for this compilation.</param>
    /// <returns>The command result type, if present.</returns>
    private static ITypeSymbol? GetCommandResultType(ITypeSymbol messageType, LiteBusKnownSymbols knownSymbols)
    {
        var commandWithResult = knownSymbols.ICommandWithResult;

        if (commandWithResult is null)
        {
            return null;
        }

        foreach (var candidate in messageType.AllInterfaces)
        {
            if (!SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, commandWithResult))
            {
                continue;
            }

            return candidate.TypeArguments[0];
        }

        return null;
    }
}
