using System;
using System.Collections.Concurrent;
using System.Threading;

namespace LiteBus.Transport.InMemory;

/// <summary>
///     Routes in-memory deliveries to named destination channels.
/// </summary>
public sealed class InMemoryTransportBroker : IDisposable
{
    private readonly int _destinationCapacity;

    private int _disposed;

    private readonly ConcurrentDictionary<string, InMemoryDestinationEndpoint> _endpoints =
        new(StringComparer.Ordinal);

    /// <summary>
    ///     Creates a broker with the default destination capacity from <see cref="InMemoryTransportOptions" />.
    /// </summary>
    public InMemoryTransportBroker()
        : this(new InMemoryTransportOptions())
    {
    }

    /// <summary>
    ///     Creates a broker from process-local transport settings.
    /// </summary>
    /// <param name="options">Process-local transport settings supplying the destination capacity.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The destination capacity is less than 1.</exception>
    public InMemoryTransportBroker(InMemoryTransportOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.DestinationCapacity, 1);
        _destinationCapacity = options.DestinationCapacity;
    }

    /// <summary>
    ///     Returns the shared endpoint for a destination, creating it on first use.
    /// </summary>
    /// <param name="destination">Destination name used by publishers and consumers.</param>
    /// <returns>The shared endpoint for <paramref name="destination" />.</returns>
    /// <exception cref="ArgumentException"><paramref name="destination" /> is <see langword="null" />, empty, or whitespace.</exception>
    /// <exception cref="ObjectDisposedException">The broker has been disposed.</exception>
    internal InMemoryDestinationEndpoint GetOrCreateEndpoint(string destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        return _endpoints.GetOrAdd(
            destination,
            static (_, capacity) => new InMemoryDestinationEndpoint(capacity),
            _destinationCapacity);
    }

    /// <summary>
    ///     Clears all queued deliveries, resets destination endpoints, and returns the broker to service.
    /// </summary>
    internal void Reset()
    {
        foreach (var endpoint in _endpoints.Values)
        {
            endpoint.Dispose();
        }

        _endpoints.Clear();

        // Reset revives the broker for test isolation; disposal stays terminal, so Dispose inlines its own teardown.
        Interlocked.Exchange(ref _disposed, 0);
    }

    /// <summary>
    ///     Completes every destination channel and releases destination resources.
    /// </summary>
    /// <remarks>
    ///     Disposal completes channel writers and disposes capacity guards, staying terminal unlike reset.
    ///     Repeated calls return without touching cleared state.
    /// </remarks>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        foreach (var endpoint in _endpoints.Values)
        {
            endpoint.Dispose();
        }

        _endpoints.Clear();
    }
}
