using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Outbox.Abstractions;

/// <summary>
///     Enqueues events through a bound <see cref="ITransactionalOutboxStore" /> without committing the caller transaction.
/// </summary>
public sealed class StoreBoundTransactionalOutbox : ITransactionalOutbox
{
    /// <summary>
    ///     Gets the factory used to create envelopes before store writes.
    /// </summary>
    private readonly IOutboxEnvelopeFactory _envelopeFactory;

    /// <summary>
    ///     Gets the bound outbox store participating in the caller transaction.
    /// </summary>
    private readonly ITransactionalOutboxStore _store;

    /// <summary>
    ///     Gets the shared enqueue pipeline used to create envelopes and map receipts.
    /// </summary>
    private readonly OutboxWriterCore _writerCore;

    /// <summary>
    ///     Initializes a new instance of the <see cref="StoreBoundTransactionalOutbox" /> class.
    /// </summary>
    /// <param name="store">The bound outbox store participating in the caller transaction.</param>
    /// <param name="envelopeFactory">The factory used to create envelopes before store writes.</param>
    public StoreBoundTransactionalOutbox(
        ITransactionalOutboxStore store,
        IOutboxEnvelopeFactory envelopeFactory)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(envelopeFactory);

        _store = store;
        _envelopeFactory = envelopeFactory;
        _writerCore = new OutboxWriterCore(envelopeFactory);
    }

    /// <inheritdoc />
    public Task<OutboxReceipt<TEvent>> EnqueueAsync<TEvent>(
        OutboxEnqueueItem<TEvent> item,
        CancellationToken cancellationToken = default)
        where TEvent : notnull
    {
        return _writerCore.EnqueueAsync(item, AppendAndRecordAsync, cancellationToken);
    }

    /// <inheritdoc />
    public Task<OutboxReceipt> EnqueueAsync(
        OutboxEnqueueItem item,
        CancellationToken cancellationToken = default)
    {
        return _writerCore.EnqueueAsync(item, AppendAndRecordAsync, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<OutboxReceipt>> EnqueueBatchAsync(
        IReadOnlyList<OutboxEnqueueItem> items,
        CancellationToken cancellationToken = default)
    {
        return _writerCore.EnqueueBatchAsync(
            items,
            AppendAndRecordAsync,
            cancellationToken);
    }

    /// <summary>
    ///     Appends envelopes to the bound store and reports newly enqueued immediate envelopes for dispatch after the commit.
    /// </summary>
    /// <param name="envelopes">The envelopes created for the current enqueue attempt.</param>
    /// <param name="cancellationToken">A token that cancels the write.</param>
    /// <returns>One append result per envelope, in input order.</returns>
    /// <remarks>
    ///     A duplicate submission reports the existing row instead of staging the newly created envelope, so its
    ///     immediate mark is discarded rather than recorded. When the append throws, every newly created mark is
    ///     discarded before the failure rethrows, so a failed append never leaks marks in the factory.
    /// </remarks>
    private async Task<IReadOnlyList<OutboxAppendResult>> AppendAndRecordAsync(
        IReadOnlyList<OutboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        try
        {
            var results = await OutboxWriterCore.AppendAsync(_store, envelopes, cancellationToken).ConfigureAwait(false);
            RecordStagedImmediateEnvelopes(envelopes, results);

            return results;
        }
        catch
        {
            DiscardImmediateEnvelopeMarks(envelopes);
            throw;
        }
    }

    /// <summary>
    ///     Reports newly enqueued envelopes to the factory so it records the immediate ones for dispatch after the commit.
    /// </summary>
    /// <param name="envelopes">The envelopes created for the current enqueue attempt.</param>
    /// <param name="results">The append results returned by the bound store, in input order.</param>
    private void RecordStagedImmediateEnvelopes(
        IReadOnlyList<OutboxEnvelope> envelopes,
        IReadOnlyList<OutboxAppendResult> results)
    {
        if (_envelopeFactory is not OutboxEnvelopeFactory factory)
        {
            return;
        }

        for (var index = 0; index < results.Count; index++)
        {
            var result = results[index];

            if (result.Outcome == OutboxEnqueueOutcome.Enqueued)
            {
                factory.RecordStagedImmediateEnvelope(result.Envelope.Id);
            }
            else
            {
                factory.DiscardImmediateEnvelopeMark(envelopes[index].Id);
            }
        }
    }

    /// <summary>
    ///     Discards the immediate dispatch mark of every newly created envelope in one enqueue attempt.
    /// </summary>
    /// <param name="envelopes">The envelopes created for the current enqueue attempt.</param>
    private void DiscardImmediateEnvelopeMarks(IReadOnlyList<OutboxEnvelope> envelopes)
    {
        if (_envelopeFactory is OutboxEnvelopeFactory factory)
        {
            for (var index = 0; index < envelopes.Count; index++)
            {
                factory.DiscardImmediateEnvelopeMark(envelopes[index].Id);
            }
        }
    }
}
