using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Transport.Abstractions;

/// <summary>
///     Carries one inbound transport delivery to a consumer with acknowledgement delegates for settlement.
/// </summary>
/// <remarks>
///     Invoke <see cref="AcceptAsync" />, <see cref="DiscardAsync" />, or <see cref="ReturnToQueueAsync" /> before
///     the handler returns so the broker settles the delivery exactly once.
/// </remarks>
[DebuggerDisplay("Destination = {Destination}, MessageId = {MessageId}, Redelivered = {Redelivered}")]
public sealed class TransportMessage
{
    /// <summary>
    ///     OpenTelemetry messaging system identifier supplied by the broker adapter, when available.
    /// </summary>
    /// <remarks>
    ///     Adapters supply the well-known OpenTelemetry value for their broker. LiteBus records <c>litebus</c>
    ///     when this value is absent.
    /// </remarks>
    public string? MessagingSystem { get; init; }

    /// <summary>
    ///     Delivery body. Copy or deserialize the payload before the handler returns.
    /// </summary>
    public required ReadOnlyMemory<byte> Body { get; init; }

    /// <summary>
    ///     Application headers copied from the transport message.
    /// </summary>
    public required IReadOnlyDictionary<string, object?> Headers { get; init; }

    /// <summary>
    ///     Primary destination address the message was published to, when available.
    /// </summary>
    public string? Destination { get; init; }

    /// <summary>
    ///     Route within the destination, when available.
    /// </summary>
    public string? Route { get; init; }

    /// <summary>
    ///     Transport message identifier from message properties, when present.
    /// </summary>
    public string? MessageId { get; init; }

    /// <summary>
    ///     Correlation identifier from message properties, when present.
    /// </summary>
    public string? CorrelationId { get; init; }

    /// <summary>
    ///     True when the broker previously attempted delivery.
    /// </summary>
    public bool Redelivered { get; init; }

    /// <summary>
    ///     Delegate that acknowledges successful processing of the delivery.
    /// </summary>
    public required Func<CancellationToken, Task> AckAsync { get; init; }

    /// <summary>
    ///     Delegate that negative-acknowledges the delivery.
    /// </summary>
    /// <remarks>
    ///     The delegate receives a requeue flag. When <see langword="true" />, the broker should return the message
    ///     for redelivery; otherwise the message is discarded or dead-lettered.
    /// </remarks>
    public required Func<bool, CancellationToken, Task> NackAsync { get; init; }

    /// <summary>
    ///     Acknowledges the message, signalling the broker that processing succeeded.
    /// </summary>
    /// <param name="cancellationToken">Cancels acknowledgement before the broker accepts it.</param>
    /// <returns>A task that completes when the broker has accepted the acknowledgement.</returns>
    public Task AcceptAsync(CancellationToken cancellationToken = default)
    {
        return AckAsync(cancellationToken);
    }

    /// <summary>
    ///     Rejects the message and discards it from the queue.
    /// </summary>
    /// <param name="cancellationToken">Cancels rejection before the broker accepts it.</param>
    /// <returns>A task that completes when the broker has accepted the rejection.</returns>
    public Task DiscardAsync(CancellationToken cancellationToken = default)
    {
        return NackAsync(false, cancellationToken);
    }

    /// <summary>
    ///     Rejects the message and returns it to the queue for redelivery.
    /// </summary>
    /// <param name="cancellationToken">Cancels rejection before the broker accepts it.</param>
    /// <returns>A task that completes when the broker has accepted the rejection.</returns>
    public Task ReturnToQueueAsync(CancellationToken cancellationToken = default)
    {
        return NackAsync(true, cancellationToken);
    }
}
