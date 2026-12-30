using System;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Transport.InMemory;

/// <summary>
///     Settles one in-memory delivery while preserving its destination capacity reservation across requeue.
/// </summary>
internal sealed class InMemoryDeliverySettlement
{
    private const int Pending = 0;

    private const int Settled = 1;

    private readonly InMemoryDestinationEndpoint _endpoint;

    private readonly InMemoryPendingDelivery _delivery;

    private int _state;

    internal InMemoryDeliverySettlement(
        InMemoryDestinationEndpoint endpoint,
        InMemoryPendingDelivery delivery)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(delivery);
        _endpoint = endpoint;
        _delivery = delivery;
    }

    internal Task ReleaseAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (Interlocked.CompareExchange(ref _state, Settled, Pending) == Pending)
        {
            _endpoint.ReleaseCapacity();
        }

        return Task.CompletedTask;
    }

    internal Task RejectAsync(bool requeue, CancellationToken cancellationToken)
    {
        return requeue
            ? RequeueAsync(cancellationToken)
            : ReleaseAsync(cancellationToken);
    }

    internal async Task RequeueAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (Interlocked.CompareExchange(ref _state, Settled, Pending) != Pending)
        {
            return;
        }

        var completed = false;

        try
        {
            await _endpoint.RequeueAsync(CreateRedelivery(), cancellationToken).ConfigureAwait(false);
            completed = true;
        }
        finally
        {
            if (!completed)
            {
                Volatile.Write(ref _state, Pending);
            }
        }
    }

    private InMemoryPendingDelivery CreateRedelivery()
    {
        return new InMemoryPendingDelivery
        {
            Body = _delivery.Body,
            Headers = _delivery.Headers,
            Destination = _delivery.Destination,
            Route = _delivery.Route,
            MessageId = _delivery.MessageId,
            CorrelationId = _delivery.CorrelationId,
            Redelivered = true
        };
    }
}
