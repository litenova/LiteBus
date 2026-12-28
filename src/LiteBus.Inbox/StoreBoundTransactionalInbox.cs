using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Inbox.Abstractions;

/// <summary>
///     Accepts messages through a bound <see cref="ITransactionalInboxStore" /> without committing the caller transaction.
/// </summary>
/// <example>
///     Accept an order event inside a caller transaction:
///     <code>
///         await transactionalInbox.AcceptAsync(InboxAcceptItem.From(new OrderPlaced(orderId)));
///     </code>
/// </example>
public sealed class StoreBoundTransactionalInbox : ITransactionalInbox
{
    private readonly InboxAcceptanceService _acceptanceService;

    private readonly ITransactionalInboxStore _store;

    /// <summary>
    ///     Creates a transactional inbox bound to a store that participates in the caller transaction.
    /// </summary>
    /// <param name="store">Bound inbox store that participates in the caller transaction.</param>
    /// <param name="envelopeFactory">Factory that creates envelopes before store writes.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="store" /> or <paramref name="envelopeFactory" /> is <see langword="null" />.
    /// </exception>
    public StoreBoundTransactionalInbox(
        ITransactionalInboxStore store,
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
