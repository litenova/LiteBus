using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Runs when any command mediation ends, whatever the outcome.
/// </summary>
/// <remarks>
///     Runs on every path: success, answer, denial, invalid input, failure, and cancellation. Use it to record
///     an audit trail, emit metrics, or close a unit of work. Post-handlers run on success only and error handlers
///     run on faults only; a completion handler observes the ending and cannot change it.
/// </remarks>
public interface ICommandCompletionHandler : IMessageCompletionHandler<ICommand>;
