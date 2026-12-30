using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Transport.Amqp;

/// <summary>
///     Carries one AMQP delivery to a consumer handler with settlement delegates for acknowledgement.
/// </summary>
/// <remarks>
///     Invoke <see cref="AcceptAsync" />, <see cref="DiscardAsync" />, or <see cref="ReturnToQueueAsync" /> before
///     the handler returns so the broker settles the delivery exactly once.
/// </remarks>
public sealed class AmqpReceivedMessage
{
    /// <summary>
    ///     Delivery body. Copy or deserialize the payload before the handler returns.
    /// </summary>
    public required ReadOnlyMemory<byte> Body { get; init; }

    /// <summary>
    ///     Application headers copied from the AMQP message.
    /// </summary>
    public required IReadOnlyDictionary<string, object?> Headers { get; init; }

    /// <summary>
    ///     Broker delivery tag used for acknowledgement operations.
    /// </summary>
    public required ulong DeliveryTag { get; init; }

    /// <summary>
    ///     Exchange the message was published to.
    /// </summary>
    public string? Exchange { get; init; }

    /// <summary>
    ///     Routing key the message was published with.
    /// </summary>
    public string? RoutingKey { get; init; }

    /// <summary>
    ///     Queue the message was consumed from, when the consumer tracked it.
    /// </summary>
    public string? QueueName { get; init; }

    /// <summary>
    ///     AMQP message identifier from message properties, when present.
    /// </summary>
    public string? MessageId { get; init; }

    /// <summary>
    ///     AMQP correlation identifier from message properties, when present.
    /// </summary>
    public string? CorrelationId { get; init; }

    /// <summary>
    ///     True when the broker previously attempted delivery.
    /// </summary>
    public bool Redelivered { get; init; }

    /// <summary>
    ///     Delegate that acknowledges successful processing of the delivery.
    /// </summary>
    /// <remarks>
    ///     Call <see cref="AcceptAsync" /> instead of invoking this delegate directly.
    /// </remarks>
    public required Func<bool, CancellationToken, Task> AckDelegate { get; init; }

    /// <summary>
    ///     Delegate that negative-acknowledges the delivery so the broker can requeue or dead-letter it.
    /// </summary>
    /// <remarks>
    ///     Call <see cref="DiscardAsync" /> or <see cref="ReturnToQueueAsync" /> instead of invoking this delegate
    ///     directly.
    /// </remarks>
    public required Func<bool, bool, CancellationToken, Task> NackDelegate { get; init; }

    /// <summary>
    ///     Acknowledges the message, signalling the broker that processing succeeded.
    /// </summary>
    /// <param name="cancellationToken">Cancels acknowledgement before the broker accepts it.</param>
    /// <returns>A task that completes when the broker has accepted the acknowledgement.</returns>
    public Task AcceptAsync(CancellationToken cancellationToken = default)
    {
        return AckDelegate(false, cancellationToken);
    }

    /// <summary>
    ///     Rejects the message and discards it from the queue.
    /// </summary>
    /// <remarks>
    ///     Discard malformed messages that cannot succeed on redelivery.
    /// </remarks>
    /// <param name="cancellationToken">Cancels rejection before the broker accepts it.</param>
    /// <returns>A task that completes when the broker has accepted the rejection.</returns>
    public Task DiscardAsync(CancellationToken cancellationToken = default)
    {
        return NackDelegate(false, false, cancellationToken);
    }

    /// <summary>
    ///     Rejects the message and returns it to the queue for redelivery.
    /// </summary>
    /// <remarks>
    ///     Return messages with transient failures that can succeed on redelivery.
    /// </remarks>
    /// <param name="cancellationToken">Cancels rejection before the broker accepts it.</param>
    /// <returns>A task that completes when the broker has accepted the rejection.</returns>
    public Task ReturnToQueueAsync(CancellationToken cancellationToken = default)
    {
        return NackDelegate(false, true, cancellationToken);
    }
}
