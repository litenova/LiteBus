using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Storage.PostgreSql;
using Marten;

namespace LiteBus.Outbox.Storage.Marten;

/// <summary>
///     Enqueues outbox rows through the current Marten document session so documents and outbox rows commit together.
/// </summary>
/// <remarks>
///     <para>
///         Each staged envelope is queued on the session with <c>QueueSqlCommand</c> using the schema-owned insert
///         from <see cref="PostgreSqlOutboxSchema" />. The row is written only when the session
///         <c>SaveChangesAsync</c> commits; disposing the session without saving stores nothing.
///     </para>
///     <para>
///         A lookup reads committed rows on a separate connection, and a concurrent insert of the same id or key that
///         wins the race is absorbed by <c>ON CONFLICT DO NOTHING</c>, so the receipt then says
///         <see cref="OutboxEnqueueOutcome.Enqueued" /> though the other row was kept.
///     </para>
/// </remarks>
/// <example>
///     Enqueue an event inside a handler so it commits with the handler documents:
///     <code>
///         await transactionalOutbox.EnqueueAsync(OutboxEnqueueItem&lt;OrderPlaced&gt;.From(new OrderPlaced(orderId)));
///     </code>
/// </example>
public sealed class MartenTransactionalOutbox : ITransactionalOutbox
{
    private readonly IOutboxEnvelopeFactory _envelopeFactory;

    private readonly IDocumentSession _session;

    private readonly OutboxWriterCore _writerCore;

    private readonly PostgreSqlOutboxStore _lookupStore;

    private readonly PostgreSqlOutboxStoreOptions _options;

    private readonly Dictionary<Guid, OutboxEnvelope> _queuedByMessageId = new();

    private readonly Dictionary<string, OutboxEnvelope> _queuedByIdempotencyScope = new(StringComparer.Ordinal);

    /// <summary>
    ///     Creates the transactional outbox over a scoped document session with the supplied envelope factory.
    /// </summary>
    /// <param name="session">Document session that carries queued outbox inserts until it saves.</param>
    /// <param name="envelopeFactory">Factory that creates envelopes before session staging.</param>
    /// <param name="registration">PostgreSQL store registration holding the data source used for duplicate lookups and the options used for the insert.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="session" />, <paramref name="envelopeFactory" />, or <paramref name="registration" />
    ///     is <see langword="null" />.
    /// </exception>
    public MartenTransactionalOutbox(
        IDocumentSession session,
        IOutboxEnvelopeFactory envelopeFactory,
        PostgreSqlOutboxStoreRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(envelopeFactory);
        ArgumentNullException.ThrowIfNull(registration);

        _session = session;
        _envelopeFactory = envelopeFactory;
        _writerCore = new OutboxWriterCore(envelopeFactory);
        _lookupStore = new PostgreSqlOutboxStore(registration.DataSource, registration.Options);
        _options = registration.Options;
    }

    /// <inheritdoc />
    public Task<OutboxReceipt<TEvent>> EnqueueAsync<TEvent>(
        OutboxEnqueueItem<TEvent> item,
        CancellationToken cancellationToken = default)
        where TEvent : notnull
    {
        return _writerCore.EnqueueAsync(item, StageAsync, cancellationToken);
    }

    /// <inheritdoc />
    public Task<OutboxReceipt> EnqueueAsync(
        OutboxEnqueueItem item,
        CancellationToken cancellationToken = default)
    {
        return _writerCore.EnqueueAsync(item, StageAsync, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<OutboxReceipt>> EnqueueBatchAsync(
        IReadOnlyList<OutboxEnqueueItem> items,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);

        if (items.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<OutboxReceipt>>([]);
        }

        return _writerCore.EnqueueBatchAsync(
            items,
            StageBatchAsync,
            cancellationToken);
    }

    /// <summary>
    ///     Stages one envelope through the document session or returns an existing row for duplicate submissions.
    /// </summary>
    /// <param name="envelope">The envelope created for the current enqueue attempt.</param>
    /// <param name="cancellationToken">Cancels the duplicate lookup before completion.</param>
    /// <returns>The staged or existing envelope with its enqueue outcome.</returns>
    /// <remarks>
    ///     A duplicate submission discards the newly created envelope immediate mark, and a staging failure discards
    ///     it before the failure rethrows, so neither path leaks a mark in the factory. Recording a newly staged
    ///     envelope consumes its mark.
    /// </remarks>
    private async Task<OutboxAppendResult> StageAsync(OutboxEnvelope envelope, CancellationToken cancellationToken)
    {
        try
        {
            var queued = FindQueuedEnvelope(envelope);

            if (queued is not null)
            {
                ThrowIfStrictConflict(envelope, queued);
                DiscardImmediateEnvelopeMark(envelope.Id);
                return new OutboxAppendResult(queued, OutboxEnqueueOutcome.AlreadyEnqueued);
            }

            var existing = await _lookupStore
                .FindExistingOrDefaultAsync(envelope.Id, envelope.TenantId, envelope.IdempotencyKey, cancellationToken)
                .ConfigureAwait(false);

            if (existing is not null)
            {
                ThrowIfStrictConflict(envelope, existing);
                DiscardImmediateEnvelopeMark(envelope.Id);
                return new OutboxAppendResult(existing, OutboxEnqueueOutcome.AlreadyEnqueued);
            }

            var statement = PostgreSqlOutboxSchema.CreateInsertStatement(envelope, _options);
            _session.QueueSqlCommand('?', statement.FormatSql('?'), [.. statement.Values]);
            TrackQueuedEnvelope(envelope);
            RecordStagedImmediateEnvelope(envelope.Id);

            return new OutboxAppendResult(envelope, OutboxEnqueueOutcome.Enqueued);
        }
        catch
        {
            DiscardImmediateEnvelopeMark(envelope.Id);
            throw;
        }
    }

    private async Task<IReadOnlyList<OutboxAppendResult>> StageBatchAsync(
        IReadOnlyList<OutboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        var staged = new OutboxAppendResult[envelopes.Count];

        for (var index = 0; index < envelopes.Count; index++)
        {
            staged[index] = await StageAsync(envelopes[index], cancellationToken).ConfigureAwait(false);
        }

        return staged;
    }

    private OutboxEnvelope? FindQueuedEnvelope(OutboxEnvelope envelope)
    {
        if (_queuedByMessageId.TryGetValue(envelope.Id, out var byMessageId))
        {
            return byMessageId;
        }

        if (!string.IsNullOrWhiteSpace(envelope.IdempotencyKey) &&
            _queuedByIdempotencyScope.TryGetValue(
                DurableIdempotencyScope.CreateScopeKey(envelope.TenantId, envelope.IdempotencyKey),
                out var byScope))
        {
            return byScope;
        }

        return null;
    }

    private void TrackQueuedEnvelope(OutboxEnvelope envelope)
    {
        _queuedByMessageId[envelope.Id] = envelope;

        if (!string.IsNullOrWhiteSpace(envelope.IdempotencyKey))
        {
            _queuedByIdempotencyScope[DurableIdempotencyScope.CreateScopeKey(envelope.TenantId, envelope.IdempotencyKey)] =
                envelope;
        }
    }

    private void RecordStagedImmediateEnvelope(Guid envelopeId)
    {
        if (_envelopeFactory is OutboxEnvelopeFactory factory)
        {
            factory.RecordStagedImmediateEnvelope(envelopeId);
        }
    }

    private void DiscardImmediateEnvelopeMark(Guid envelopeId)
    {
        if (_envelopeFactory is OutboxEnvelopeFactory factory)
        {
            factory.DiscardImmediateEnvelopeMark(envelopeId);
        }
    }

    private static void ThrowIfStrictConflict(OutboxEnvelope envelope, OutboxEnvelope existing)
    {
        if (envelope.IdempotencyConflictMode == IdempotencyConflictMode.Strict &&
            !PostgreSqlOutboxStore.HasSameSubmission(envelope, existing))
        {
            throw new IdempotencyConflictException(
                $"An outbox message with idempotency key '{envelope.IdempotencyKey}' or message id '{envelope.Id}' already exists.");
        }
    }
}
