using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Inbox.Abstractions;
using LiteBus.Inbox.Abstractions.Exceptions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Transport.Abstractions;

namespace LiteBus.Inbox.Ingress;

/// <summary>
///     Maps transport deliveries into <see cref="IInbox.AcceptAsync(InboxAcceptItem, System.Threading.CancellationToken)" /> acceptance calls.
/// </summary>
public sealed class TransportInboxIngressHandler
{
    private readonly IContractReader _contractRegistry;

    private readonly IInbox _inbox;

    private readonly TransportInboxIngressMappingOptions _mappingOptions;

    private readonly TransportInboxIngressOptions _options;

    private readonly IMessageSerializer _messageSerializer;

    /// <summary>
    ///     Creates a handler from an inbox writer, contract reader, serializer, and ingress options.
    /// </summary>
    /// <param name="inbox">Inbox writer that accepts deserialized messages.</param>
    /// <param name="contractRegistry">Registry that resolves persisted contracts back to CLR types.</param>
    /// <param name="messageSerializer">Serializer that hydrates transport message bodies.</param>
    /// <param name="options">Ingress options that control body limits and delivery authorization.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="inbox" />, <paramref name="contractRegistry" />, <paramref name="messageSerializer" />, or
    ///     <paramref name="options" /> is <see langword="null" />.
    /// </exception>
    public TransportInboxIngressHandler(
        IInbox inbox,
        IContractReader contractRegistry,
        IMessageSerializer messageSerializer,
        TransportInboxIngressOptions options)
    {
        ArgumentNullException.ThrowIfNull(inbox);
        _inbox = inbox;
        ArgumentNullException.ThrowIfNull(contractRegistry);
        _contractRegistry = contractRegistry;
        ArgumentNullException.ThrowIfNull(messageSerializer);
        _messageSerializer = messageSerializer;
        ArgumentNullException.ThrowIfNull(options);
        _options = options;

        options.Safety.Validate();
        _mappingOptions = new TransportInboxIngressMappingOptions(
            _options.Safety.RequireStableIdentity,
            _options.Safety.TrustApplicationHeaders);
    }

    /// <summary>
    ///     Accepts one transport delivery into the inbox store.
    /// </summary>
    /// <param name="message">The received transport delivery.</param>
    /// <param name="cancellationToken">Cancels deserialization and the store write before completion.</param>
    /// <returns>A task that completes when the inbox accepts the message.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    /// <exception cref="InboxIngressException">The delivery body exceeds the configured limit or carries invalid transport headers.</exception>
    public async Task AcceptAsync(TransportMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        try
        {
            var item = await BuildAcceptItemAsync(message, cancellationToken).ConfigureAwait(false);
            await _inbox.AcceptAsync(item, cancellationToken).ConfigureAwait(false);
        }
        catch (TransportHeaderMappingException exception)
        {
            throw new InboxIngressException(exception.Message, exception);
        }
    }

    /// <summary>
    ///     Accepts multiple transport deliveries into the inbox store in one batch store round trip.
    /// </summary>
    /// <param name="messages">The received transport deliveries.</param>
    /// <param name="cancellationToken">Cancels deserialization and the store write before completion.</param>
    /// <returns>A task that completes when the inbox accepts every message.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="messages" /> is <see langword="null" />.</exception>
    /// <exception cref="InboxIngressException">A delivery body exceeds the configured limit or carries invalid transport headers.</exception>
    public async Task AcceptBatchAsync(
        IReadOnlyList<TransportMessage> messages,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);

        if (messages.Count == 0)
        {
            return;
        }

        try
        {
            var items = new InboxAcceptItem[messages.Count];

            for (var index = 0; index < messages.Count; index++)
            {
                var message = messages[index];

                items[index] = await BuildAcceptItemAsync(message, cancellationToken).ConfigureAwait(false);
            }

            await _inbox.AcceptBatchAsync(items, cancellationToken).ConfigureAwait(false);
        }
        catch (TransportHeaderMappingException exception)
        {
            throw new InboxIngressException(exception.Message, exception);
        }
    }

    private async Task<InboxAcceptItem> BuildAcceptItemAsync(
        TransportMessage message,
        CancellationToken cancellationToken)
    {
        if (_options.Safety.MaxMessageBytes > 0 && message.Body.Length > _options.Safety.MaxMessageBytes)
        {
            throw new InboxIngressException(
                $"Ingress rejected a delivery body of {message.Body.Length} bytes because it exceeds MaxMessageBytes ({_options.Safety.MaxMessageBytes}).");
        }

        if (_options.Safety.AuthorizeDeliveryAsync is { } authorize)
        {
            await authorize(message, cancellationToken).ConfigureAwait(false);
        }

        var contractName = TransportInboxIngressMapper.GetRequiredHeader(message, TransportHeaders.ContractName);
        var contractVersion = TransportInboxIngressMapper.GetRequiredContractVersion(message);
        var messageType = _contractRegistry.GetMessageType(contractName, contractVersion);
        var payload = Encoding.UTF8.GetString(message.Body.Span);

        var deserialized = await _messageSerializer
            .DeserializeAsync(messageType, payload, cancellationToken)
            .ConfigureAwait(false);

        var metadata = TransportInboxIngressMapper.ToInboxAcceptMetadata(message, _mappingOptions);

        return InboxAcceptItem.From(deserialized, metadata);
    }
}
