using System;
using System.Threading;
using LiteBus.Commands.Abstractions;
using LiteBus.Commands.Batching;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Pipeline;

namespace LiteBus.Commands.Nesting;

/// <summary>
///     Denies a second independent command dispatched from inside the same enclosing non-command mediation scope.
/// </summary>
/// <remarks>
///     <para>
///         A boundary or adapter handler that runs outside the command axis has no unit of work of its own. Delegating
///         to a single internal command (or a single <see cref="ICommandBatchMediator" /> batch) keeps one atomic
///         commit per boundary call. Dispatching a second standalone command after the first would commit twice,
///         leaving the first change persisted if the second fails.
///     </para>
///     <para>
///         Commands running inside the same <see cref="ICommandBatchMediator" /> batch share one commit boundary and
///         are allowed together; a second batch or a standalone command outside that batch in the same enclosing scope
///         is denied. Nested commands under a command ancestor remain the responsibility of
///         <see cref="ForbidNestedCommandsRule" />.
///     </para>
///     <para>
///         The dispatch marker is recorded before the first command executes, so one enclosing mediation scope allows
///         at most one command commit boundary regardless of whether the first command succeeded or was refused.
///     </para>
/// </remarks>
public sealed class ForbidMultipleCommandsPerScopeRule : IMediationNestingRule
{
    /// <summary>
    ///     The code carried by the denial: a second independent command was sent within one enclosing mediation scope.
    /// </summary>
    public const string MultipleCommandsInScope = "commands.multiple-commands-in-scope";

    /// <summary>
    ///     Synchronizes checking and recording the first command dispatch in an enclosing execution context so
    ///     concurrent command sends inside one enclosing mediation cannot race past the check.
    /// </summary>
    private readonly Lock _gate = new();

    /// <inheritdoc />
    public Verdict Evaluate(MediationNestingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!typeof(ICommand).IsAssignableFrom(context.MessageType))
        {
            return Verdict.Allow;
        }

        IExecutionContext? outermost = null;

        foreach (var ancestor in context.Ancestors())
        {
            if (ancestor.MessageType is not null && typeof(ICommand).IsAssignableFrom(ancestor.MessageType))
            {
                // Command-inside-command nesting is owned by ForbidNestedCommandsRule.
                return Verdict.Allow;
            }

            if (!ancestor.Data.Contains<BroadcastExecutionMarker>())
            {
                outermost = ancestor;
            }
        }

        if (outermost is null)
        {
            return Verdict.Allow;
        }

        var currentBatchId = CommandBatchNesting.CurrentBatchId;

        lock (_gate)
        {
            if (outermost.Data.TryGet<EnclosingCommandDispatchRecord>(out var existing))
            {
                if (existing.BatchId is not null &&
                    currentBatchId is not null &&
                    string.Equals(existing.BatchId, currentBatchId, StringComparison.Ordinal))
                {
                    return Verdict.Allow;
                }

                var enclosingName = outermost.MessageType?.FullName ?? outermost.MessageType?.Name ?? "enclosing mediation";
                var firstCommandName = existing.FirstCommandType.FullName ?? existing.FirstCommandType.Name;
                var nextCommandName = context.MessageType.FullName ?? context.MessageType.Name;

                return Verdict.Deny(
                    $"Command '{nextCommandName}' cannot be sent from inside '{enclosingName}' because command "
                    + $"'{firstCommandName}' already claimed the single commit boundary for this scope. Use "
                    + "ICommandBatchMediator for multiple commands in one atomic commit, or coordinate separate "
                    + "commits asynchronously through the outbox or a saga.",
                    MultipleCommandsInScope);
            }

            outermost.Data.Set(new EnclosingCommandDispatchRecord(context.MessageType, currentBatchId));
            return Verdict.Allow;
        }
    }
}
