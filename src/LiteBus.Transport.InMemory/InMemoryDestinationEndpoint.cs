using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace LiteBus.Transport.InMemory;

/// <summary>
///     One destination endpoint backed by a bounded channel.
/// </summary>
internal sealed class InMemoryDestinationEndpoint : IDisposable
{
    private readonly Channel<InMemoryPendingDelivery> _channel;

    private readonly SemaphoreSlim _capacity;

    internal InMemoryDestinationEndpoint(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);

        _channel = Channel.CreateBounded<InMemoryPendingDelivery>(
            new BoundedChannelOptions(capacity)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = false,
                SingleWriter = false,
                AllowSynchronousContinuations = false
            });

        _capacity = new SemaphoreSlim(capacity, capacity);
    }

    internal ChannelReader<InMemoryPendingDelivery> Reader => _channel.Reader;

    internal async Task EnqueueAsync(
        InMemoryPendingDelivery delivery,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(delivery);

        await _capacity.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await _channel.Writer.WriteAsync(delivery, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _capacity.Release();
            throw;
        }
    }

    internal async Task RequeueAsync(
        InMemoryPendingDelivery delivery,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        await _channel.Writer.WriteAsync(delivery, cancellationToken).ConfigureAwait(false);
    }

    internal void ReleaseCapacity()
    {
        try
        {
            ReleaseCapacityCore();
        }
        catch (ObjectDisposedException)
        {
            // The endpoint was disposed by a concurrent reset; capacity accounting is gone with it.
        }
    }

    private void ReleaseCapacityCore()
    {
        _capacity.Release();
    }

    internal bool TryComplete()
    {
        return _channel.Writer.TryComplete();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _channel.Writer.TryComplete();
        _capacity.Dispose();
    }
}
