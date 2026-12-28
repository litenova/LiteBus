using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Inbox.Abstractions;

namespace LiteBus.Inbox;

/// <summary>
///     Serializes a message and writes it to the inbox store as the default <see cref="IInbox" /> implementation.
/// </summary>
/// <remarks>
///     <para>
///         Performs acceptance work only: contract lookup, serialization, metadata mapping, and write to the configured
///         <see cref="IInboxStore" />. Execution belongs to <see cref="PipelinedInboxProcessor" /> and the configured
///         <see cref="IInboxDispatcher" /> registered separately from the core inbox module.
///     </para>
///     <para>
///         The runtime message type is used for contract lookup so closed generic instances are stored with the contract
///         registered for that closed type.
///     </para>
/// </remarks>
/// <example>
///     Accept an order event into the inbox:
///     <code>
///         await inbox.AcceptAsync(InboxAcceptItem.From(new OrderPlaced(orderId)));
///     </code>
/// </example>
public sealed class Inbox : IInbox
{
    private readonly InboxAcceptanceService _acceptanceService;

    private readonly IInboxStore _store;

    /// <summary>
    ///     Creates an inbox writer from a store and an envelope factory.
    /// </summary>
    /// <param name="store">Inbox store that persists newly accepted envelopes.</param>
    /// <param name="envelopeFactory">Factory that creates envelopes before store writes.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="store" /> or <paramref name="envelopeFactory" /> is <see langword="null" />.
    /// </exception>
    public Inbox(
        IInboxStore store,
        IInboxEnvelopeFactory envelopeFactory)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(envelopeFactory);
        _store = store;
        _acceptanceService = new InboxAcceptanceService(envelopeFactory);
    }

    /// <inheritdoc />
    public Task<InboxReceipt<TMessage>> AcceptAsync<TMessage>(
        InboxAcceptItem<TMessage> item,
        CancellationToken cancellationToken = default)
        where TMessage : notnull
    {
        return _acceptanceService.AcceptAsync(
            item,
            (envelope, token) => _store.AddAsync(envelope, token),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<InboxReceipt> AcceptAsync(
        InboxAcceptItem item,
        CancellationToken cancellationToken = default)
    {
        return _acceptanceService.AcceptAsync(
            item,
            (envelope, token) => _store.AddAsync(envelope, token),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<InboxReceipt>> AcceptBatchAsync(
        IReadOnlyList<InboxAcceptItem> items,
        CancellationToken cancellationToken = default)
    {
        return _acceptanceService.AcceptBatchAsync(
            items,
            (envelopes, token) => _store.AddBatchAsync(envelopes, token),
            cancellationToken);
    }
}
