using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports non-command message handlers that dispatch more than one independent command commit boundary along
///     one execution path.
/// </summary>
/// <remarks>
///     <para>
///         A boundary or adapter handler registered on <c>IMessageMediator</c> runs outside the command unit of work
///         and may legitimately delegate to a single internal command or a single <c>ICommandBatchMediator</c> batch.
///         Sending two independent commands sequentially, or sending a command inside a loop, commits each command
///         separately and leaves partial writes if a later command fails.
///     </para>
///     <para>
///         Mutually exclusive branches of the same <c>if</c>/<c>else</c> or <c>switch</c> statement are not reported,
///         because only one branch executes per invocation.
///     </para>
///     <para>
///         Set <c>litebus_forbid_multiple_commands_per_scope = true</c> in <c>.editorconfig</c> to report this rule
///         at warning. Without the option the rule reports nothing. The runtime counterpart is
///         <c>CommandModuleBuilder.ForbidMultipleCommandsPerScope()</c>.
///     </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MultipleCommandsInMessageHandlerAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    ///     The <c>.editorconfig</c> key that enables reporting at warning severity.
    /// </summary>
    internal const string ForbidMultipleCommandsOption = "litebus_forbid_multiple_commands_per_scope";

    /// <summary>
    ///     Handle method names inspected for multiple command dispatches.
    /// </summary>
    private static readonly string[] HandleMethodNames = ["HandleAsync", "Handle"];

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.MultipleCommandsInMessageHandler];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(RegisterAnalysis);
    }

    /// <summary>
    ///     Registers method-body analysis when the compilation references messaging main handler contracts and a
    ///     command mediator contract.
    /// </summary>
    /// <param name="context">The compilation start analysis context.</param>
    private static void RegisterAnalysis(CompilationStartAnalysisContext context)
    {
        var symbols = LiteBusCompilationCache.Get(context.Compilation).Symbols;

        var hasMessageHandler =
            symbols.IAsyncMessageHandler is not null ||
            symbols.IAsyncMessageHandlerWithResult is not null ||
            symbols.IMessageHandlerWithResult is not null;

        if (!hasMessageHandler)
        {
            return;
        }

        if (symbols.ICommandMediator is null && symbols.ICommandBatchMediator is null)
        {
            return;
        }

        context.RegisterOperationBlockAction(blockContext => AnalyzeOperationBlock(blockContext, symbols));
    }

    /// <summary>
    ///     Analyzes a message handler's handle method body for multiple independent command dispatches.
    /// </summary>
    /// <param name="context">The operation block analysis context.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    private static void AnalyzeOperationBlock(OperationBlockAnalysisContext context, LiteBusKnownSymbols symbols)
    {
        if (context.OwningSymbol is not IMethodSymbol method ||
            method.ContainingType is not { } handlerType ||
            !IsHandleMethod(method))
        {
            return;
        }

        if (!SymbolEqualityComparer.Default.Equals(handlerType.ContainingAssembly, context.Compilation.Assembly))
        {
            return;
        }

        var syntaxTree = method.DeclaringSyntaxReferences.Length > 0
            ? method.DeclaringSyntaxReferences[0].SyntaxTree
            : null;

        if (syntaxTree is null || !IsOptionEnabled(context, syntaxTree))
        {
            return;
        }

        if (!IsNonCommandNonEventNonReadOnlyMessageHandler(handlerType, symbols))
        {
            return;
        }

        var dispatches = new List<(IInvocationOperation Invocation, string Target)>();

        foreach (var block in context.OperationBlocks)
        {
            CollectCommandDispatches(block, symbols, dispatches);
        }

        if (dispatches.Count == 0)
        {
            return;
        }

        var reported = new HashSet<IInvocationOperation>();

        foreach (var (invocation, target) in dispatches)
        {
            if (IsInsideLoop(invocation))
            {
                Report(context, handlerType, invocation, target, reported);
            }
        }

        for (var i = 1; i < dispatches.Count; i++)
        {
            var current = dispatches[i];

            if (reported.Contains(current.Invocation))
            {
                continue;
            }

            for (var j = 0; j < i; j++)
            {
                if (!AreMutuallyExclusive(dispatches[j].Invocation, current.Invocation))
                {
                    Report(context, handlerType, current.Invocation, current.Target, reported);
                    break;
                }
            }
        }
    }

    /// <summary>
    ///     Reports LB1036 once per offending invocation.
    /// </summary>
    /// <param name="context">The operation block analysis context.</param>
    /// <param name="handlerType">The enclosing message handler type.</param>
    /// <param name="invocation">The offending command dispatch invocation.</param>
    /// <param name="target">The display name of the invoked mediator method.</param>
    /// <param name="reported">The set of invocations already reported.</param>
    private static void Report(
        OperationBlockAnalysisContext context,
        INamedTypeSymbol handlerType,
        IInvocationOperation invocation,
        string target,
        HashSet<IInvocationOperation> reported)
    {
        if (!reported.Add(invocation))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.MultipleCommandsInMessageHandler,
            invocation.Syntax.GetLocation(),
            handlerType.Name,
            target));
    }

    /// <summary>
    ///     Recursively collects command and command-batch dispatch invocations from an operation subtree.
    /// </summary>
    /// <param name="operation">The root operation to inspect.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <param name="dispatches">The list receiving matching command dispatch invocations.</param>
    private static void CollectCommandDispatches(
        IOperation operation,
        LiteBusKnownSymbols symbols,
        List<(IInvocationOperation Invocation, string Target)> dispatches)
    {
        if (operation is IInvocationOperation invocation)
        {
            var target = GetCommandDispatchTarget(invocation.TargetMethod, symbols);

            if (target is not null)
            {
                dispatches.Add((invocation, target));
            }
        }

        foreach (var child in operation.ChildOperations)
        {
            CollectCommandDispatches(child, symbols, dispatches);
        }
    }

    /// <summary>
    ///     Determines whether an invocation dispatches a command or a command batch.
    /// </summary>
    /// <param name="method">The invoked method symbol.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <returns>The mediator interface and method name, or <see langword="null" /> when not a command dispatch.</returns>
    private static string? GetCommandDispatchTarget(IMethodSymbol method, LiteBusKnownSymbols symbols)
    {
        var receiverType = GetReceiverType(method);

        if (receiverType is null)
        {
            return null;
        }

        if (symbols.ICommandMediator is not null &&
            IsReceiver(receiverType, symbols.ICommandMediator) &&
            method.Name is "SendAsync" or "TrySendAsync")
        {
            return "LiteBus.Commands.Abstractions.ICommandMediator." + method.Name;
        }

        if (symbols.ICommandBatchMediator is not null &&
            IsReceiver(receiverType, symbols.ICommandBatchMediator) &&
            method.Name is "SendManyAsync" or "TrySendManyAsync")
        {
            return "LiteBus.Commands.Abstractions.ICommandBatchMediator." + method.Name;
        }

        return null;
    }

    /// <summary>
    ///     Determines whether the type implements a messaging-level main handler for a message that is neither a
    ///     command, nor an event, nor a read-only message.
    /// </summary>
    /// <param name="handlerType">The candidate handler type.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <returns><see langword="true" /> when the handler is a non-command, non-event, non-read-only message handler.</returns>
    private static bool IsNonCommandNonEventNonReadOnlyMessageHandler(
        INamedTypeSymbol handlerType,
        LiteBusKnownSymbols symbols)
    {
        var matchedCustomMessageHandler = false;

        foreach (var candidate in handlerType.AllInterfaces)
        {
            var original = candidate.OriginalDefinition;

            if ((symbols.ICommandHandler is not null &&
                 SymbolEqualityComparer.Default.Equals(original, symbols.ICommandHandler)) ||
                (symbols.ICommandHandlerWithResult is not null &&
                 SymbolEqualityComparer.Default.Equals(original, symbols.ICommandHandlerWithResult)) ||
                (symbols.IEventHandler is not null &&
                 SymbolEqualityComparer.Default.Equals(original, symbols.IEventHandler)) ||
                (symbols.IQueryHandler is not null &&
                 SymbolEqualityComparer.Default.Equals(original, symbols.IQueryHandler)))
            {
                return false;
            }

            if (candidate.TypeArguments.Length == 0 || !IsMessagingMainHandler(original, symbols))
            {
                continue;
            }

            var messageType = candidate.TypeArguments[0];

            if (CommandHandlerAnalysis.IsCommandMessage(messageType, symbols) ||
                CommandHandlerAnalysis.IsEventMessage(messageType, symbols) ||
                CommandHandlerAnalysis.IsReadOnlyMessage(messageType, symbols))
            {
                return false;
            }

            matchedCustomMessageHandler = true;
        }

        return matchedCustomMessageHandler;
    }

    /// <summary>
    ///     Determines whether an open generic interface definition is a messaging-level main handler contract.
    /// </summary>
    /// <param name="interfaceDefinition">The open generic interface definition.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <returns><see langword="true" /> when the interface is a messaging main handler contract.</returns>
    private static bool IsMessagingMainHandler(INamedTypeSymbol interfaceDefinition, LiteBusKnownSymbols symbols)
    {
        return (symbols.IAsyncMessageHandler is not null &&
                SymbolEqualityComparer.Default.Equals(interfaceDefinition, symbols.IAsyncMessageHandler)) ||
               (symbols.IAsyncMessageHandlerWithResult is not null &&
                SymbolEqualityComparer.Default.Equals(interfaceDefinition, symbols.IAsyncMessageHandlerWithResult)) ||
               (symbols.IMessageHandlerWithResult is not null &&
                SymbolEqualityComparer.Default.Equals(interfaceDefinition, symbols.IMessageHandlerWithResult));
    }

    /// <summary>
    ///     Determines whether the method is a handler entry point named <c>HandleAsync</c> or <c>Handle</c>.
    /// </summary>
    /// <param name="method">The candidate method symbol.</param>
    /// <returns><see langword="true" /> when the method is a handle entry point.</returns>
    private static bool IsHandleMethod(IMethodSymbol method)
    {
        if (method.MethodKind != MethodKind.Ordinary)
        {
            return false;
        }

        foreach (var name in HandleMethodNames)
        {
            if (string.Equals(method.Name, name, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether an operation lies inside any loop construct in the enclosing method.
    /// </summary>
    /// <param name="operation">The operation to inspect.</param>
    /// <returns><see langword="true" /> when a loop encloses the operation; otherwise, <see langword="false" />.</returns>
    private static bool IsInsideLoop(IOperation operation)
    {
        for (var current = operation.Parent; current is not null; current = current.Parent)
        {
            if (current is ILoopOperation)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether two invocations sit in mutually exclusive arms of a shared conditional or switch
    ///     operation so at most one of them can run in a single method invocation.
    /// </summary>
    /// <param name="first">The first invocation operation.</param>
    /// <param name="second">The second invocation operation.</param>
    /// <returns><see langword="true" /> when the two invocations are in distinct arms of the same branch.</returns>
    private static bool AreMutuallyExclusive(IOperation first, IOperation second)
    {
        var firstAncestors = new Dictionary<IOperation, IOperation>();
        IOperation? child = first;

        for (var parent = first.Parent; parent is not null; child = parent, parent = parent.Parent)
        {
            firstAncestors[parent] = child;
        }

        child = second;

        for (var parent = second.Parent; parent is not null; child = parent, parent = parent.Parent)
        {
            if (!firstAncestors.TryGetValue(parent, out var firstBranch))
            {
                continue;
            }

            if (ReferenceEquals(firstBranch, child))
            {
                return false;
            }

            return parent switch
            {
                IConditionalOperation conditional =>
                    (ReferenceEquals(firstBranch, conditional.WhenTrue) && ReferenceEquals(child, conditional.WhenFalse)) ||
                    (ReferenceEquals(firstBranch, conditional.WhenFalse) && ReferenceEquals(child, conditional.WhenTrue)),
                ISwitchOperation switchOperation =>
                    !ReferenceEquals(firstBranch, child) &&
                    !ReferenceEquals(firstBranch, switchOperation.Value) &&
                    !ReferenceEquals(child, switchOperation.Value),
                ISwitchExpressionOperation switchExpression =>
                    !ReferenceEquals(firstBranch, child) &&
                    !ReferenceEquals(firstBranch, switchExpression.Value) &&
                    !ReferenceEquals(child, switchExpression.Value),
                IBlockOperation =>
                    BranchExitsBeforeSibling(firstBranch, first),
                _ => false
            };
        }

        return false;
    }

    /// <summary>
    ///     Determines whether a statement inside a block encloses <paramref name="operation" /> in a conditional branch
    ///     that unconditionally exits the method before control can reach subsequent statements in the same block.
    /// </summary>
    /// <param name="statement">The enclosing statement in the shared block.</param>
    /// <param name="operation">The operation inside <paramref name="statement" />.</param>
    /// <returns><see langword="true" /> when the branch containing <paramref name="operation" /> always returns or throws.</returns>
    private static bool BranchExitsBeforeSibling(IOperation statement, IOperation operation)
    {
        if (statement is not IConditionalOperation conditional)
        {
            return false;
        }

        if (conditional.WhenTrue is not null && ContainsOperation(conditional.WhenTrue, operation))
        {
            return AlwaysExits(conditional.WhenTrue);
        }

        if (conditional.WhenFalse is not null && ContainsOperation(conditional.WhenFalse, operation))
        {
            return AlwaysExits(conditional.WhenFalse);
        }

        return false;
    }

    /// <summary>
    ///     Determines whether <paramref name="ancestor" /> equals or encloses <paramref name="target" />.
    /// </summary>
    /// <param name="ancestor">The candidate ancestor operation.</param>
    /// <param name="target">The target operation.</param>
    /// <returns><see langword="true" /> when <paramref name="target" /> is inside <paramref name="ancestor" />.</returns>
    private static bool ContainsOperation(IOperation ancestor, IOperation target)
    {
        for (var current = target; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether executing <paramref name="operation" /> unconditionally transfers control out of the
    ///     enclosing method via return or throw.
    /// </summary>
    /// <param name="operation">The operation to inspect.</param>
    /// <returns><see langword="true" /> when execution cannot fall through past <paramref name="operation" />.</returns>
    private static bool AlwaysExits(IOperation operation)
    {
        return operation switch
        {
            IReturnOperation or IThrowOperation => true,
            IBlockOperation { Operations.Length: > 0 } block => AlwaysExits(block.Operations[block.Operations.Length - 1]),
            IConditionalOperation { WhenTrue: not null, WhenFalse: not null } conditional =>
                AlwaysExits(conditional.WhenTrue) && AlwaysExits(conditional.WhenFalse),
            _ => false
        };
    }

    /// <summary>
    ///     Determines whether LB1036 reporting is enabled for the syntax tree.
    /// </summary>
    /// <param name="context">The operation block analysis context.</param>
    /// <param name="tree">The syntax tree holding the handle method.</param>
    /// <returns><see langword="true" /> when <c>litebus_forbid_multiple_commands_per_scope</c> is <c>true</c>.</returns>
    private static bool IsOptionEnabled(OperationBlockAnalysisContext context, SyntaxTree tree)
    {
        if (context.Options.AnalyzerConfigOptionsProvider.GetOptions(tree).TryGetValue(ForbidMultipleCommandsOption, out var treeValue) &&
            treeValue is not null)
        {
            return string.Equals(treeValue.Trim(), "true", StringComparison.OrdinalIgnoreCase);
        }

        if (context.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue(ForbidMultipleCommandsOption, out var globalValue) &&
            globalValue is not null)
        {
            return string.Equals(globalValue.Trim(), "true", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    /// <summary>
    ///     Gets the receiver type of a method call, following extension method receivers.
    /// </summary>
    /// <param name="method">The invoked method symbol.</param>
    /// <returns>The receiver type, if it can be determined.</returns>
    private static ITypeSymbol? GetReceiverType(IMethodSymbol method)
    {
        if (method.ReducedFrom is IMethodSymbol original)
        {
            return original.Parameters.Length > 0 ? original.Parameters[0].Type : null;
        }

        if (method.IsExtensionMethod)
        {
            return method.Parameters.Length > 0 ? method.Parameters[0].Type : null;
        }

        return method.ContainingType;
    }

    /// <summary>
    ///     Determines whether the receiver type matches or implements the target mediator interface.
    /// </summary>
    /// <param name="receiverType">The receiver type symbol.</param>
    /// <param name="mediator">The mediator interface symbol.</param>
    /// <returns><see langword="true" /> when the receiver is or implements the mediator contract.</returns>
    private static bool IsReceiver(ITypeSymbol receiverType, INamedTypeSymbol mediator)
    {
        if (SymbolEqualityComparer.Default.Equals(receiverType.OriginalDefinition, mediator))
        {
            return true;
        }

        foreach (var candidate in receiverType.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, mediator))
            {
                return true;
            }
        }

        return false;
    }
}
