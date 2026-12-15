using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Outbox.Abstractions;

/// <summary>
///     Observes in-flight background immediate outbox dispatches so shutdown hooks and integration tests can wait
///     until every triggered dispatch has finished.
/// </summary>
public interface IOutboxImmediateDispatchMonitor
{
    /// <summary>
    ///     Gets the number of background immediate dispatch operations currently running.
    /// </summary>
    int InFlightCount { get; }

    /// <summary>
    ///     Completes when every background immediate dispatch started before or during the wait has finished.
    /// </summary>
    /// <param name="cancellationToken">A token that cancels waiting without cancelling the running dispatches.</param>
    /// <returns>A task that completes when no background immediate dispatch is in flight.</returns>
    Task WaitForInFlightAsync(CancellationToken cancellationToken = default);
}
