using LiteBus.Events.Abstractions;
using LiteBus.Messaging.Abstractions;

// <docs-snippet efcore-outbox-immediate-handler>
namespace LiteBus.Samples.Documentation.Orders;

/// <summary>
///     Updates the order projection as soon as the order event is published.
/// </summary>
[DispatchImmediately]
public sealed class OrderProjectionHandler : IEventHandler<OrderSubmitted>
{
    private readonly IOrderProjectionStore _projectionStore;

    public OrderProjectionHandler(IOrderProjectionStore projectionStore)
    {
        _projectionStore = projectionStore;
    }

    public Task HandleAsync(OrderSubmitted message, CancellationToken cancellationToken = default)
    {
        return _projectionStore.UpsertAsync(message.OrderId, cancellationToken);
    }
}
// </docs-snippet>
