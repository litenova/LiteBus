using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Inbox.Abstractions;
using LiteBus.Inbox.Storage.InMemory;
using LiteBus.Messaging.Abstractions.Processing;

namespace LiteBus.Testing;

/// <summary>
///     In-memory inbox store double for unit and integration tests.
/// </summary>
/// <remarks>
///     Implements the writer, lease, state, dead-letter, retention, and diagnostics roles on one process-local instance.
///     Prefer this type over wiring production storage modules when tests only need deterministic inbox behaviour.
///     The transactional writer marker is included so tests can resolve an in-memory
///     <see cref="ITransactionalInbox" /> without a database; writes commit immediately because the in-memory
///     backend has no transaction boundary to enlist in.
/// </remarks>
public sealed class TestInboxStore :
    IInboxStore,
    IInboxProcessingStore,
    IInboxOperationsStore,
    ITransactionalInboxStore
{
    private readonly InMemoryInboxStore _inner;

    /// <summary>
    ///     Creates a store over a backing in-memory store with <paramref name="options" /> limits when supplied.
    /// </summary>
    /// <param name="options">Optional store limits applied to the backing in-memory implementation.</param>
    /// <param name="timeProvider">Optional clock used for lease expiry when requests omit an explicit timestamp.</param>
    public TestInboxStore(InMemoryInboxStoreOptions? options = null, TimeProvider? timeProvider = null)
    {
        _inner = new InMemoryInboxStore(options, timeProvider);
    }

    /// <inheritdoc />
    public Task<RequeueResult> RequeueAsync(IReadOnlyList<Guid> messageIds, CancellationToken cancellationToken = default)
    {
        return _inner.RequeueAsync(messageIds, cancellationToken);
    }

    /// <inheritdoc />
    public Task<int> DeleteCompletedOlderThanAsync(DateTimeOffset olderThan, CancellationToken cancellationToken = default)
    {
        return _inner.DeleteCompletedOlderThanAsync(olderThan, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<InboxStatus, int>> GetStatusCountsAsync(CancellationToken cancellationToken = default)
    {
        return _inner.GetStatusCountsAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task<StoreSchemaInfo> GetSchemaInfoAsync(CancellationToken cancellationToken = default)
    {
        return _inner.GetSchemaInfoAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task<InboxMessagePage> QueryAsync(
        InboxMessageFilter filter,
        InboxMessagePageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        return _inner.QueryAsync(filter, pageRequest, cancellationToken);
    }

    /// <inheritdoc />
    public Task<int> PurgeAsync(InboxMessageFilter filter, CancellationToken cancellationToken = default)
    {
        return _inner.PurgeAsync(filter, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<InboxEnvelope>> LeasePendingAsync(
        InboxLeaseRequest request,
        CancellationToken cancellationToken = default)
    {
        return _inner.LeasePendingAsync(request, cancellationToken);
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
    public Task<PersistResult> PersistAsync(IReadOnlyList<InboxEnvelope> envelopes, CancellationToken cancellationToken = default)
    {
        return _inner.PersistAsync(envelopes, cancellationToken);
    }

    /// <inheritdoc />
    public Task<InboxAppendResult> AddAsync(InboxEnvelope envelope, CancellationToken cancellationToken = default)
    {
        return _inner.AddAsync(envelope, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<InboxAppendResult>> AddBatchAsync(
        IReadOnlyList<InboxEnvelope> envelopes,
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
    public InboxEnvelope Get(Guid messageId)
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
