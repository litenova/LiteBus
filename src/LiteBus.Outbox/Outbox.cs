using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Outbox.Abstractions;

namespace LiteBus.Outbox;

/// <summary>
///     Default writer that turns an event instance into an outbox envelope.
/// </summary>
/// <remarks>
///     <para>
///         The writer performs only acceptance work: contract lookup, serialization, metadata mapping, and append to the
///         configured <see cref="IOutboxStore" />. It does not publish the event. Publication belongs to
///         <see cref="PipelinedOutboxProcessor" /> and the configured <see cref="IOutboxDispatcher" />.
///     </para>
///     <para>
///         Contract lookup always uses <c>event.GetType()</c> so closed generic event instances are stored with the
///         contract
///         registered for that closed type. Stable message identity is supplied through
///         <see cref="OutboxEnqueueMetadata.Identity" />.
///     </para>
/// </remarks>
public sealed class Outbox : IOutbox
{
    /// <summary>
    ///     Gets the outbox writer store used to persist newly accepted envelopes.
    /// </summary>
    private readonly IOutboxStore _store;

    /// <summary>
    ///     Gets the factory used to create envelopes and discard immediate marks after direct appends.
    /// </summary>
    private readonly IOutboxEnvelopeFactory _envelopeFactory;

    /// <summary>
    ///     Gets the shared enqueue pipeline used to create envelopes and map receipts.
    /// </summary>
    private readonly OutboxWriterCore _writerCore;

    /// <summary>
    ///     Initializes a new instance of the <see cref="Outbox" /> class.
    /// </summary>
    /// <param name="store">The outbox writer store used to persist newly accepted envelopes.</param>
    /// <param name="envelopeFactory">The factory used to create envelopes before store writes.</param>
    public Outbox(
        IOutboxStore store,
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
        return _writerCore.EnqueueAsync(item, AppendAndDiscardImmediateMarksAsync, cancellationToken);
    }

    /// <inheritdoc />
    public Task<OutboxReceipt> EnqueueAsync(
        OutboxEnqueueItem item,
        CancellationToken cancellationToken = default)
    {
        return _writerCore.EnqueueAsync(item, AppendAndDiscardImmediateMarksAsync, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<OutboxReceipt>> EnqueueBatchAsync(
        IReadOnlyList<OutboxEnqueueItem> items,
        CancellationToken cancellationToken = default)
    {
        return _writerCore.EnqueueBatchAsync(
            items,
            AppendAndDiscardImmediateMarksAsync,
            cancellationToken);
    }

    /// <summary>
    ///     Appends envelopes directly to the store and discards their immediate dispatch marks.
    /// </summary>
    /// <param name="envelopes">The envelopes created for the current enqueue attempt.</param>
    /// <param name="cancellationToken">A token that cancels the write.</param>
    /// <returns>One append result per envelope, in input order.</returns>
    /// <remarks>
    ///     Direct appends bypass the commit listener, so nothing stages these envelopes for dispatch after a commit.
    ///     Discarding each mark keeps the factory mark set bounded. When the append throws, the marks are discarded
    ///     before the failure rethrows, so a failed append never leaks them; the caller retries the enqueue and
    ///     creation marks the envelopes again.
    /// </remarks>
    private async Task<IReadOnlyList<OutboxAppendResult>> AppendAndDiscardImmediateMarksAsync(
        IReadOnlyList<OutboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        try
        {
            var results = await OutboxWriterCore.AppendAsync(_store, envelopes, cancellationToken).ConfigureAwait(false);
            DiscardImmediateEnvelopeMarks(envelopes);

            return results;
        }
        catch
        {
            DiscardImmediateEnvelopeMarks(envelopes);
            throw;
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
