using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Runs when mediation of any query ends, whatever the outcome.
/// </summary>
/// <remarks>
///     Runs exactly once on every path: success, answer, denial, invalid input, failure, and cancellation. Use it
///     to record that a read happened, including refused reads; post-handlers do not run on refusal and never
///     observe those endings. The handler observes the ending and cannot change it.
/// </remarks>
public interface IQueryCompletionHandler : IMessageCompletionHandler<IQuery>;
