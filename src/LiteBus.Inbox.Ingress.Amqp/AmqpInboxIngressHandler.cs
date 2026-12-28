using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Inbox.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Transport;
using LiteBus.Transport.Abstractions;
using LiteBus.Transport.Amqp;

namespace LiteBus.Inbox.Ingress.Amqp;

/// <summary>
///     Maps AMQP deliveries into <see cref="IInbox.AcceptAsync{TMessage}(InboxAcceptItem{TMessage}, System.Threading.CancellationToken)" /> acceptance calls.
/// </summary>
/// <remarks>
///     Delegates to <see cref="TransportInboxIngressHandler" /> after converting
///     <see cref="AmqpReceivedMessage" /> to <see cref="TransportMessage" />.
/// </remarks>
public sealed class AmqpInboxIngressHandler
{
    private readonly TransportInboxIngressHandler _inner;

    /// <summary>
    ///     Creates a handler that accepts AMQP deliveries into <paramref name="inbox" /> using <paramref name="options" />.
    /// </summary>
    /// <param name="inbox">The inbox writer used to accept deserialized messages.</param>
    /// <param name="contractRegistry">The registry used to resolve persisted contracts back to CLR types.</param>
    /// <param name="messageSerializer">The serializer used to hydrate AMQP message bodies.</param>
    /// <param name="options">The ingress options that control body limits and delivery authorization.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="inbox" />, <paramref name="contractRegistry" />, <paramref name="messageSerializer" />, or <paramref name="options" /> is <see langword="null" />.
    /// </exception>
    public AmqpInboxIngressHandler(
        IInbox inbox,
        IContractReader contractRegistry,
        IMessageSerializer messageSerializer,
        TransportInboxIngressOptions options)
    {
        _inner = new TransportInboxIngressHandler(inbox, contractRegistry, messageSerializer, options);
    }

    /// <summary>
    ///     Accepts one AMQP delivery into the inbox store.
    /// </summary>
    /// <param name="message">The received AMQP delivery.</param>
    /// <param name="cancellationToken">Cancels deserialization or the store write before acceptance completes.</param>
    /// <returns>A task that completes when the inbox accepts the message.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    public Task AcceptAsync(AmqpReceivedMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        return _inner.AcceptAsync(ToTransportMessage(message), cancellationToken);
    }

    /// <summary>
    ///     Accepts multiple AMQP deliveries into the inbox store in one round trip.
    /// </summary>
    /// <param name="messages">The received AMQP deliveries.</param>
    /// <param name="cancellationToken">Cancels deserialization or the store write before acceptance completes.</param>
    /// <returns>A task that completes when the inbox accepts every message.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="messages" /> is <see langword="null" />.</exception>
    public Task AcceptBatchAsync(
        IReadOnlyList<AmqpReceivedMessage> messages,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);

        if (messages.Count == 0)
        {
            return Task.CompletedTask;
        }

        if (messages.Count == 1)
        {
            return AcceptAsync(messages[0], cancellationToken);
        }

        return _inner.AcceptBatchAsync(messages.Select(ToTransportMessage).ToArray(), cancellationToken);
    }

    /// <summary>
    ///     Converts an AMQP delivery to the transport-neutral message model.
    /// </summary>
    /// <param name="message">The received AMQP delivery.</param>
    /// <returns>The transport message passed to the inner handler.</returns>
    /// <remarks>
    ///     Uses the consuming queue when known so broker-scoped idempotency does not merge rows across queues bound
    ///     to one exchange.
    /// </remarks>
    private static TransportMessage ToTransportMessage(AmqpReceivedMessage message)
    {
        return new TransportMessage
        {
            MessagingSystem = TransportMessagingSystems.RabbitMq,
            Body = message.Body,
            Headers = message.Headers,
            Destination = message.QueueName ?? message.Exchange,
            Route = message.RoutingKey,
            MessageId = message.MessageId,
            CorrelationId = message.CorrelationId,
            Redelivered = message.Redelivered,
            AckAsync = message.AcceptAsync,
            NackAsync = (requeue, token) => message.NackDelegate(false, requeue, token)
        };
    }
}
