using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Runs when mediation of <typeparamref name="TCommand" /> ends and receives the typed result when one was produced.
/// </summary>
/// <typeparam name="TCommand">The command type this completion handler observes.</typeparam>
/// <typeparam name="TCommandResult">The result type produced by the command.</typeparam>
/// <remarks>
///     Runs on every path: success, answer, denial, invalid input, failure, and cancellation. The result is present
///     only where the pipeline produced one, which the context reports through
///     <see cref="MessageCompletionContext{TCommand,TCommandResult}.HasResult" />. The handler observes the ending
///     and cannot change it.
/// </remarks>
public interface ICommandCompletionHandler<TCommand, TCommandResult> : IMessageCompletionHandler<TCommand, TCommandResult>
    where TCommand : ICommand<TCommandResult>;
