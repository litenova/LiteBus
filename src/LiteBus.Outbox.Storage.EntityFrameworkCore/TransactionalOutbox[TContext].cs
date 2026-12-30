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
    private readonly TContext _dbContext;

    private readonly IOutboxEnvelopeFactory _envelopeFactory;

    private readonly LiteBusOutboxSaveChangesInterceptor _interceptor;

    private readonly OutboxWriterCore _writerCore;

    /// <summary>
    ///     Creates a transactional outbox that stages envelopes for <paramref name="dbContext" /> through
    ///     <paramref name="interceptor" />.
    /// </summary>
    /// <param name="interceptor">The interceptor that stages envelopes for the active context.</param>
    /// <param name="dbContext">The database context that owns the ambient transaction.</param>
    /// <param name="envelopeFactory">The factory that creates envelopes before interceptor staging.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null" />.</exception>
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
    /// <param name="cancellationToken">Cancels the existing-row lookup before completion.</param>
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

    private static OutboxMessageEntity? FindLocalMatch(IOutboxDbContext outboxDbContext, OutboxEnvelope envelope)
    {
        var normalizedTenantId = EfCoreIdempotencyResolution.NormalizeTenantId(envelope.TenantId);

        return outboxDbContext.OutboxMessages.Local.FirstOrDefault(message =>
            message.Id == envelope.Id ||
            !string.IsNullOrWhiteSpace(envelope.IdempotencyKey) &&
            string.Equals(message.IdempotencyKey, envelope.IdempotencyKey, StringComparison.Ordinal) &&
            EfCoreIdempotencyResolution.NormalizeTenantId(message.TenantId) == normalizedTenantId);
    }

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
