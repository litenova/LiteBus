using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Runs when mediation of <typeparamref name="TCommand" /> ends, whatever the outcome.
/// </summary>
/// <typeparam name="TCommand">The command type this completion handler observes.</typeparam>
/// <remarks>
///     Runs on every path: success, answer, denial, invalid input, failure, and cancellation. The handler observes
///     the ending and cannot change it. Use the result-typed completion handler when the handler needs the result
///     value with its static type.
/// </remarks>
public interface ICommandCompletionHandler<TCommand> : IMessageCompletionHandler<TCommand>
    where TCommand : ICommand;
