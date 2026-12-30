using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Transport.Abstractions;

namespace LiteBus.Testing;

/// <summary>
///     In-memory transport double with controllable publish outcomes and recorded publications.
/// </summary>
/// <remarks>
///     All members are thread-safe. The one-shot failure is consumed atomically, so exactly one concurrent
///     <see cref="PublishAsync" /> call observes it.
/// </remarks>
public sealed class TestMessageTransport : ITransportPublisher
{
    private readonly ConcurrentQueue<TransportPublishRequest> _published = new();

    private Exception? _nextPublishException;

    private volatile bool _isDisconnected;

    /// <summary>
    ///     Exception thrown by the next <see cref="PublishAsync" /> call.
    /// </summary>
    /// <value>
    ///     The failure is single-use: each <see cref="PublishAsync" /> call consumes it atomically, so exactly one
    ///     concurrent publish observes a scripted exception. Set to <see langword="null" /> to publish successfully.
    /// </value>
    public Exception? NextPublishException
    {
        get => Volatile.Read(ref _nextPublishException);
        set => Volatile.Write(ref _nextPublishException, value);
    }

    /// <summary>
    ///     Disconnected state of the test transport.
    /// </summary>
    /// <value>
    ///     When <see langword="true" />, <see cref="PublishAsync" /> throws <see cref="InvalidOperationException" />.
    ///     Default is <see langword="false" />.
    /// </value>
    public bool IsDisconnected
    {
        get => _isDisconnected;
        set => _isDisconnected = value;
    }

    /// <summary>
    ///     Gets a snapshot of the publications recorded since construction or the last <see cref="Clear" /> call.
    /// </summary>
    /// <value>One entry per successful publish, in publish order.</value>
    public IReadOnlyCollection<TransportPublishRequest> Published => _published.ToArray();

    /// <inheritdoc />
    public Task PublishAsync(TransportPublishRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (IsDisconnected)
        {
            throw new InvalidOperationException("Test transport is disconnected.");
        }

        var exception = Interlocked.Exchange(ref _nextPublishException, null);

        if (exception is not null)
        {
            throw exception;
        }

        _published.Enqueue(request);
        return Task.CompletedTask;
    }

    /// <summary>
    ///     Clears recorded publications and resets failure state.
    /// </summary>
    public void Clear()
    {
        while (_published.TryDequeue(out _))
        {
        }

        Interlocked.Exchange(ref _nextPublishException, null);
        IsDisconnected = false;
    }
}
