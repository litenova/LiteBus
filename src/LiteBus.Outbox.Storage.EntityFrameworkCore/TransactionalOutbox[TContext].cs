using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Outbox.Abstractions;
using LiteBus.Storage.EntityFrameworkCore.Stores;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Outbox.Storage.EntityFrameworkCore;

/// <summary>
///     Enqueues events through <see cref="LiteBusOutboxSaveChangesInterceptor" /> so contract resolution and
///     serialization follow the same path as <see cref="IOutbox" /> while rows commit with the active
///     <see cref="DbContext" /> transaction.
/// </summary>
/// <remarks>
///     <para>
///         Both conflict modes resolve tracked, pending, and persisted rows by message identifier or tenant-scoped
///         idempotency key before staging. A message identifier that already exists for another tenant is always an
///         <see cref="IdempotencyConflictException" />, regardless of conflict mode, so a second tenant's message is
///         never silently dropped behind the first tenant's row. <see cref="IdempotencyConflictMode.Strict" /> throws
///         <see cref="IdempotencyConflictException" /> for conflicting content known at staging time; only concurrent
///         races surface as <see cref="DbUpdateException" /> on <c>SaveChanges</c> and roll back the caller unit of work.
///     </para>
/// </remarks>
/// <typeparam name="TContext">The application database context type bound to the current scope.</typeparam>
public sealed class TransactionalOutbox<TContext> : ITransactionalOutbox<TContext>
    where TContext : DbContext
{
    /// <summary>
    ///     Gets the database context that owns the ambient transaction for staged envelopes.
    /// </summary>
    private readonly TContext _dbContext;

    /// <summary>
    ///     Gets the factory used to create envelopes before interceptor staging.
    /// </summary>
    private readonly IOutboxEnvelopeFactory _envelopeFactory;

    /// <summary>
    ///     Gets the interceptor that queues envelopes until the next <c>SaveChanges</c> call.
    /// </summary>
    private readonly LiteBusOutboxSaveChangesInterceptor _interceptor;

    /// <summary>
    ///     Gets the shared enqueue pipeline used to create envelopes and map receipts.
    /// </summary>
    private readonly OutboxWriterCore _writerCore;

    /// <summary>
    ///     Initializes a new instance of the <see cref="TransactionalOutbox{TContext}" /> class.
    /// </summary>
    /// <param name="interceptor">The interceptor that stages envelopes for the active context.</param>
    /// <param name="dbContext">The database context that owns the ambient transaction.</param>
    /// <param name="envelopeFactory">The factory used to create envelopes before interceptor staging.</param>
    public TransactionalOutbox(
        LiteBusOutboxSaveChangesInterceptor interceptor,
        TContext dbContext,
        IOutboxEnvelopeFactory envelopeFactory)
    {
        ArgumentNullException.ThrowIfNull(interceptor);
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(envelopeFactory);

        _interceptor = interceptor;
        _dbContext = dbContext;
        _envelopeFactory = envelopeFactory;
        _writerCore = new OutboxWriterCore(envelopeFactory);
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
    ///     Resolves a batch before adding any new envelopes to the interceptor pending queue.
    /// </summary>
    /// <param name="envelopes">The envelopes created for the current enqueue batch.</param>
    /// <param name="cancellationToken">The token used to cancel existing-row lookups.</param>
    /// <returns>The staged or existing envelope outcome for every batch item.</returns>
    private async Task<IReadOnlyList<OutboxAppendResult>> StageBatchAsync(
        IReadOnlyList<OutboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        try
        {
            var staged = new OutboxAppendResult[envelopes.Count];
            var pending = new List<OutboxEnvelope>(envelopes.Count);

            for (var index = 0; index < envelopes.Count; index++)
            {
                var envelope = envelopes[index];
                var existing = await FindExistingAsync(envelope, cancellationToken, pending).ConfigureAwait(false);

                if (existing is not null)
                {
                    ThrowIfCrossTenantMessageIdMatch(envelope, existing);

                    if (envelope.IdempotencyConflictMode == IdempotencyConflictMode.Strict)
                    {
                        ThrowIfStrictConflict(envelope, existing);
                    }

                    DiscardImmediateEnvelopeMark(envelope.Id);
                    staged[index] = new OutboxAppendResult(existing, OutboxEnqueueOutcome.AlreadyEnqueued);
                    continue;
                }

                staged[index] = new OutboxAppendResult(envelope, OutboxEnqueueOutcome.Enqueued);
                pending.Add(envelope);
            }

            foreach (var envelope in pending)
            {
                _interceptor.Enqueue(_dbContext, envelope);
            }

            RecordStagedImmediateEnvelopes(staged);

            return staged;
        }
        catch
        {
            DiscardImmediateEnvelopeMarks(envelopes);
            throw;
        }
    }

    /// <summary>
    ///     Stages one envelope through the save-changes interceptor or returns an existing row for duplicate submissions.
    /// </summary>
    /// <param name="envelope">The envelope created for the current enqueue attempt.</param>
    /// <param name="cancellationToken">The token used to cancel the lookup.</param>
    /// <returns>The staged or existing envelope with its enqueue outcome.</returns>
    /// <remarks>
    ///     Strict conflict mode resolves known duplicates here and throws for conflicting content; only concurrent races
    ///     unknown at staging time are left for the database unique index to reject during <c>SaveChanges</c>. A
    ///     duplicate submission discards the newly created envelope immediate mark, and a staging failure discards it
    ///     before the failure rethrows, so neither path leaks a mark in the factory.
    /// </remarks>
    private async Task<OutboxAppendResult> StageAsync(OutboxEnvelope envelope, CancellationToken cancellationToken)
    {
        try
        {
            var existing = await FindExistingAsync(envelope, cancellationToken).ConfigureAwait(false);

            if (existing is not null)
            {
                ThrowIfCrossTenantMessageIdMatch(envelope, existing);

                if (envelope.IdempotencyConflictMode == IdempotencyConflictMode.Strict)
                {
                    ThrowIfStrictConflict(envelope, existing);
                }

                DiscardImmediateEnvelopeMark(envelope.Id);
                return new OutboxAppendResult(existing, OutboxEnqueueOutcome.AlreadyEnqueued);
            }

            _interceptor.Enqueue(_dbContext, envelope);
            RecordStagedImmediateEnvelope(envelope.Id);
            return new OutboxAppendResult(envelope, OutboxEnqueueOutcome.Enqueued);
        }
        catch
        {
            DiscardImmediateEnvelopeMark(envelope.Id);
            throw;
        }
    }

    /// <summary>
    ///     Reports newly staged envelopes to the factory so it records the immediate ones for dispatch after the commit.
    /// </summary>
    /// <param name="staged">The staged or existing envelope outcome for every batch item.</param>
    private void RecordStagedImmediateEnvelopes(OutboxAppendResult[] staged)
    {
        for (var index = 0; index < staged.Length; index++)
        {
            var result = staged[index];

            if (result.Outcome == OutboxEnqueueOutcome.Enqueued)
            {
                RecordStagedImmediateEnvelope(result.Envelope.Id);
            }
        }
    }

    /// <summary>
    ///     Reports one newly staged envelope to the factory so it records it when marked for immediate dispatch.
    /// </summary>
    /// <param name="envelopeId">The staged envelope identifier.</param>
    private void RecordStagedImmediateEnvelope(Guid envelopeId)
    {
        if (_envelopeFactory is OutboxEnvelopeFactory factory)
        {
            factory.RecordStagedImmediateEnvelope(envelopeId);
        }
    }

    /// <summary>
    ///     Discards the immediate dispatch mark recorded for one newly created envelope identifier.
    /// </summary>
    /// <param name="envelopeId">The newly created envelope identifier whose mark is discarded.</param>
    private void DiscardImmediateEnvelopeMark(Guid envelopeId)
    {
        if (_envelopeFactory is OutboxEnvelopeFactory factory)
        {
            factory.DiscardImmediateEnvelopeMark(envelopeId);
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

    /// <summary>
    ///     Finds an existing outbox row matching the attempted message identifier or tenant-scoped idempotency key.
    /// </summary>
    /// <param name="envelope">The envelope created for the current enqueue attempt.</param>
    /// <param name="cancellationToken">The token used to cancel the lookup.</param>
    /// <param name="pendingBatch">New envelopes resolved earlier in the current batch, when resolving a batch.</param>
    /// <returns>The existing envelope when one is already tracked or persisted; otherwise <see langword="null" />.</returns>
    private async Task<OutboxEnvelope?> FindExistingAsync(
        OutboxEnvelope envelope,
        CancellationToken cancellationToken,
        IReadOnlyList<OutboxEnvelope>? pendingBatch = null)
    {
        if (_dbContext is not IOutboxDbContext outboxDbContext)
        {
            return null;
        }

        var local = FindLocalMatch(outboxDbContext, envelope);

        if (local is not null)
        {
            return ToEnvelope(local);
        }

        if (_interceptor.TryFindPending(_dbContext, envelope, out var pending))
        {
            return pending;
        }

        if (pendingBatch is not null && FindPendingBatchMatch(pendingBatch, envelope) is { } pendingBatchMatch)
        {
            return pendingBatchMatch;
        }

        if (string.IsNullOrWhiteSpace(envelope.IdempotencyKey))
        {
            var trackedById = await outboxDbContext.OutboxMessages
                .AsNoTracking()
                .FirstOrDefaultAsync(message => message.Id == envelope.Id, cancellationToken)
                .ConfigureAwait(false);

            return trackedById is null ? null : ToEnvelope(trackedById);
        }

        var normalizedTenantId = EfCoreIdempotencyResolution.NormalizeTenantId(envelope.TenantId);

        var tracked = await outboxDbContext.OutboxMessages
            .AsNoTracking()
            .Where(message =>
                message.Id == envelope.Id ||
                message.IdempotencyKey == envelope.IdempotencyKey &&
                message.TenantId == normalizedTenantId)
            .OrderBy(message => message.Id == envelope.Id ? 0 : 1)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return tracked is null ? null : ToEnvelope(tracked);
    }

    /// <summary>
    ///     Finds an envelope already resolved for the current batch before that batch reaches the interceptor.
    /// </summary>
    /// <param name="pending">The new envelopes resolved earlier in the current batch.</param>
    /// <param name="envelope">The envelope being resolved.</param>
    /// <returns>The matching batch envelope, or <see langword="null" /> when no match exists.</returns>
    private static OutboxEnvelope? FindPendingBatchMatch(
        IReadOnlyList<OutboxEnvelope> pending,
        OutboxEnvelope envelope)
    {
        var normalizedTenantId = EfCoreIdempotencyResolution.NormalizeTenantId(envelope.TenantId);

        return pending.FirstOrDefault(candidate =>
            candidate.Id == envelope.Id ||
            !string.IsNullOrWhiteSpace(envelope.IdempotencyKey) &&
            string.Equals(candidate.IdempotencyKey, envelope.IdempotencyKey, StringComparison.Ordinal) &&
            EfCoreIdempotencyResolution.NormalizeTenantId(candidate.TenantId) == normalizedTenantId);
    }

    /// <summary>
    ///     Finds a tracked outbox row matching the attempted message identifier or tenant-scoped idempotency key.
    /// </summary>
    /// <param name="outboxDbContext">The outbox database context bound to the current scope.</param>
    /// <param name="envelope">The envelope created for the current enqueue attempt.</param>
    /// <returns>The tracked entity when one matches; otherwise <see langword="null" />.</returns>
    private static OutboxMessageEntity? FindLocalMatch(IOutboxDbContext outboxDbContext, OutboxEnvelope envelope)
    {
        var normalizedTenantId = EfCoreIdempotencyResolution.NormalizeTenantId(envelope.TenantId);

        return outboxDbContext.OutboxMessages.Local.FirstOrDefault(message =>
            message.Id == envelope.Id ||
            !string.IsNullOrWhiteSpace(envelope.IdempotencyKey) &&
            string.Equals(message.IdempotencyKey, envelope.IdempotencyKey, StringComparison.Ordinal) &&
            EfCoreIdempotencyResolution.NormalizeTenantId(message.TenantId) == normalizedTenantId);
    }

    /// <summary>
    ///     Maps a persistence entity to an outbox envelope.
    /// </summary>
    /// <param name="entity">The tracked or queried outbox entity.</param>
    /// <returns>The mapped outbox envelope.</returns>
    private static OutboxEnvelope ToEnvelope(OutboxMessageEntity entity)
    {
        return new OutboxEnvelope
        {
            Id = entity.Id,
            ContractName = entity.ContractName,
            ContractVersion = entity.ContractVersion,
            Payload = entity.Payload,
            Topic = entity.Topic,
            Handler = entity.Handler,
            CreatedAt = entity.CreatedAt,
            VisibleAfter = entity.VisibleAfter,
            Status = entity.Status,
            AttemptCount = entity.AttemptCount,
            IdempotencyKey = entity.IdempotencyKey,
            LeaseOwner = entity.LeaseOwner,
            LeaseExpiresAt = entity.LeaseExpiresAt,
            LastError = entity.LastError,
            CorrelationId = entity.CorrelationId,
            CausationId = entity.CausationId,
            TenantId = entity.TenantId,
            TraceContext = entity.TraceContext,
            PublishedAt = entity.PublishedAt
        };
    }

    /// <summary>
    ///     Throws when a message identifier already exists for another tenant.
    /// </summary>
    /// <param name="envelope">The envelope created for the current enqueue attempt.</param>
    /// <param name="existing">The staged or stored envelope that shares the message identifier.</param>
    /// <exception cref="IdempotencyConflictException">
    ///     The existing envelope shares the message id but belongs to a different tenant.
    /// </exception>
    /// <remarks>
    ///     The message identifier lookup is global while the idempotency-key lookup is tenant-scoped, so only an
    ///     identifier match can span tenants. Returning the foreign row would expose its metadata and silently drop
    ///     the second tenant's message, so a cross-tenant identifier hit is always a conflict, regardless of the
    ///     configured conflict mode. This matches the guard in <see cref="EfCoreOutboxStore" />.
    /// </remarks>
    private static void ThrowIfCrossTenantMessageIdMatch(OutboxEnvelope envelope, OutboxEnvelope existing)
    {
        if (existing.Id == envelope.Id &&
            !string.Equals(
                EfCoreIdempotencyResolution.NormalizeTenantId(envelope.TenantId),
                EfCoreIdempotencyResolution.NormalizeTenantId(existing.TenantId),
                StringComparison.Ordinal))
        {
            throw new IdempotencyConflictException(
                $"An outbox message with message id '{envelope.Id}' already exists for a different tenant.");
        }
    }

    /// <summary>
    ///     Throws when a strict submission differs from the envelope already staged or stored for its identifier.
    /// </summary>
    /// <param name="envelope">The envelope created for the current enqueue attempt.</param>
    /// <param name="existing">The staged or stored envelope that caused the conflict.</param>
    private static void ThrowIfStrictConflict(OutboxEnvelope envelope, OutboxEnvelope existing)
    {
        if (envelope.IdempotencyConflictMode != IdempotencyConflictMode.Strict)
        {
            return;
        }

        if (envelope.Id == existing.Id &&
            string.Equals(envelope.ContractName, existing.ContractName, StringComparison.Ordinal) &&
            envelope.ContractVersion == existing.ContractVersion &&
            string.Equals(envelope.Payload, existing.Payload, StringComparison.Ordinal) &&
            string.Equals(envelope.Topic, existing.Topic, StringComparison.Ordinal) &&
            string.Equals(envelope.Handler, existing.Handler, StringComparison.Ordinal) &&
            string.Equals(envelope.IdempotencyKey, existing.IdempotencyKey, StringComparison.Ordinal) &&
            string.Equals(envelope.CorrelationId, existing.CorrelationId, StringComparison.Ordinal) &&
            string.Equals(envelope.CausationId, existing.CausationId, StringComparison.Ordinal) &&
            string.Equals(
                DurableTenantId.Normalize(envelope.TenantId),
                DurableTenantId.Normalize(existing.TenantId),
                StringComparison.Ordinal))
        {
            return;
        }

        throw new IdempotencyConflictException(
            $"An outbox message with idempotency key '{envelope.IdempotencyKey}' or message id '{envelope.Id}' already exists.");
    }
}
