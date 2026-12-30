using LiteBus.Messaging.Abstractions;

namespace LiteBus.Events.Abstractions;

/// <summary>
///     Runs when mediation of any event ends, whatever the outcome.
/// </summary>
/// <remarks>
///     Runs exactly once on every path: success, answer, denial, invalid input, failure, and cancellation. Because
///     one event reaches several handlers, the outcome describes the broadcast as a whole. The handler observes the
///     ending and cannot change it.
/// </remarks>
public interface IEventCompletionHandler : IMessageCompletionHandler<IEvent>;
