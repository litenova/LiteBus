using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Storage.InMemory;

namespace LiteBus.Testing;

/// <summary>
///     In-memory outbox store double for unit and integration tests.
/// </summary>
/// <remarks>
///     Implements the writer, lease, state, dead-letter, retention, and diagnostics roles on one process-local instance.
///     Prefer this type over wiring production storage modules when tests only need deterministic outbox behaviour.
///     The transactional writer marker is included so tests can resolve an in-memory
///     <see cref="ITransactionalOutbox" /> without a database; writes commit immediately because the in-memory
///     backend has no transaction boundary to enlist in.
/// </remarks>
public sealed class TestOutboxStore :
    IOutboxStore,
    IOutboxProcessingStore,
    IOutboxOperationsStore,
    IOutboxTargetedLeaseStore,
    ITransactionalOutboxStore
{
    private readonly InMemoryOutboxStore _inner;

    /// <summary>
    ///     Creates a store over a backing in-memory store with <paramref name="options" /> limits when supplied.
    /// </summary>
    /// <param name="options">Optional store limits applied to the backing in-memory implementation.</param>
    /// <param name="timeProvider">Optional clock used for lease expiry when requests omit an explicit timestamp.</param>
    public TestOutboxStore(InMemoryOutboxStoreOptions? options = null, TimeProvider? timeProvider = null)
    {
        _inner = new InMemoryOutboxStore(options, timeProvider);
    }

    /// <inheritdoc />
    public Task<RequeueResult> RequeueAsync(IReadOnlyList<Guid> messageIds, CancellationToken cancellationToken = default)
    {
        return _inner.RequeueAsync(messageIds, cancellationToken);
    }

    /// <inheritdoc />
    public Task<int> DeletePublishedOlderThanAsync(DateTimeOffset olderThan, CancellationToken cancellationToken = default)
    {
        return _inner.DeletePublishedOlderThanAsync(olderThan, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<OutboxStatus, int>> GetStatusCountsAsync(CancellationToken cancellationToken = default)
    {
        return _inner.GetStatusCountsAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<OutboxFailureSummary>> GetFailureSummaryAsync(CancellationToken cancellationToken = default)
    {
        return _inner.GetFailureSummaryAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task<StoreSchemaInfo> GetSchemaInfoAsync(CancellationToken cancellationToken = default)
    {
        return _inner.GetSchemaInfoAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task<OutboxMessagePage> QueryAsync(
        OutboxMessageFilter filter,
        OutboxMessagePageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        return _inner.QueryAsync(filter, pageRequest, cancellationToken);
    }

    /// <inheritdoc />
    public Task<int> PurgeAsync(OutboxMessageFilter filter, CancellationToken cancellationToken = default)
    {
        return _inner.PurgeAsync(filter, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<OutboxEnvelope>> LeasePendingAsync(
        OutboxLeaseRequest request,
        CancellationToken cancellationToken = default)
    {
        return _inner.LeasePendingAsync(request, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<OutboxEnvelope>> LeaseByIdAsync(
        OutboxTargetedLeaseRequest request,
        CancellationToken cancellationToken = default)
    {
        return _inner.LeaseByIdAsync(request, cancellationToken);
    }

    /// <inheritdoc />
    public Task<bool> RenewLeaseAsync(
        LeaseRenewalRequest request,
        CancellationToken cancellationToken = default)
    {
        return _inner.RenewLeaseAsync(request, cancellationToken);
    }

    /// <inheritdoc />
    public Task<bool> ReleaseLeaseAsync(
        LeaseReleaseRequest request,
        CancellationToken cancellationToken = default)
    {
        return _inner.ReleaseLeaseAsync(request, cancellationToken);
    }

    /// <inheritdoc />
    public Task<bool> ReleaseByIdAsync(
        OutboxTargetedReleaseRequest request,
        CancellationToken cancellationToken = default)
    {
        return _inner.ReleaseByIdAsync(request, cancellationToken);
    }

    /// <inheritdoc />
    public Task<PersistResult> PersistAsync(IReadOnlyList<OutboxEnvelope> envelopes, CancellationToken cancellationToken = default)
    {
        return _inner.PersistAsync(envelopes, cancellationToken);
    }

    /// <inheritdoc />
    public Task<OutboxAppendResult> AddAsync(OutboxEnvelope envelope, CancellationToken cancellationToken = default)
    {
        return _inner.AddAsync(envelope, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<OutboxAppendResult>> AddBatchAsync(
        IReadOnlyList<OutboxEnvelope> envelopes,
        CancellationToken cancellationToken = default)
    {
        return _inner.AddBatchAsync(envelopes, cancellationToken);
    }

    /// <summary>
    ///     Gets the stored envelope for the supplied message identifier.
    /// </summary>
    /// <param name="messageId">The identifier of the stored envelope to return.</param>
    /// <returns>The stored envelope.</returns>
    /// <exception cref="KeyNotFoundException">No stored envelope has identifier <paramref name="messageId" />.</exception>
    public OutboxEnvelope Get(Guid messageId)
    {
        return _inner.Get(messageId);
    }

    /// <summary>
    ///     Removes every stored envelope so a test can start from an empty store.
    /// </summary>
    public void Clear()
    {
        _inner.Clear();
    }
}
