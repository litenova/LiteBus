using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Answers <typeparamref name="TCommand" /> before its handler runs, supplying the result.
/// </summary>
/// <typeparam name="TCommand">The command type this shortcut runs for.</typeparam>
/// <typeparam name="TCommandResult">The result type the answer supplies.</typeparam>
/// <remarks>
///     The handler never runs when the shortcut answers, so the shortcut supplies the result through
///     <see cref="Shortcut{TCommandResult}.Answer" />. Returning the result an earlier execution produced, such
///     as an idempotent repeat, is the usual case. Denial belongs to the guard, which runs first.
/// </remarks>
public interface ICommandShortcut<in TCommand, TCommandResult> : IMessageShortcut<TCommand, TCommandResult>
    where TCommand : ICommand<TCommandResult>;
