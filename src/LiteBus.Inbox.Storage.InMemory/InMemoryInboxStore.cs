using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Inbox.Abstractions;
using LiteBus.Inbox.Abstractions.Exceptions;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using static LiteBus.Messaging.Abstractions.DurableMessaging.DurableIdempotencyScope;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Runtime.Abstractions.Diagnostics;

namespace LiteBus.Inbox.Storage.InMemory;

/// <summary>
///     Holds inbox envelopes in a process-local dictionary for unit tests and local development.
/// </summary>
/// <remarks>
///     <para>
///         The store keeps envelopes in a process-local dictionary and implements the writer, lease, and state roles on
///         one instance. Leasing uses the <see cref="InboxLeaseRequest.Now" /> value supplied by the processor when it is
///         set; otherwise the injected <see cref="TimeProvider" /> supplies the lease clock.
///     </para>
///     <para>
///         Concurrent callers are serialized with a lock. This is sufficient for single-process tests; it does not
///         simulate cross-process database locking.
///     </para>
/// </remarks>
public sealed class InMemoryInboxStore :
    IInboxStore,
    IInboxProcessingStore,
    IInboxOperationsStore
{
    private readonly Dictionary<Guid, InboxEnvelope> _envelopes = [];

    private readonly Dictionary<string, Guid> _idempotencyIndex = new(StringComparer.Ordinal);

    private readonly InMemoryInboxStoreOptions _options;

    private readonly object _sync = new();

    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Creates an empty store with the supplied capacity and lease options.
    /// </summary>
    /// <param name="options">Store capacity and lease options, or <see langword="null" /> for the defaults.</param>
    /// <param name="timeProvider">
    ///     Clock used for lease expiry when a lease request omits <see cref="InboxLeaseRequest.Now" />,
    ///     and for terminal timestamps on envelopes that carry none. <see langword="null" /> selects
    ///     <see cref="TimeProvider.System" />.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="options" /> carries a negative capacity or a default lease duration of zero or less.
    /// </exception>
    public InMemoryInboxStore(InMemoryInboxStoreOptions? options = null, TimeProvider? timeProvider = null)
    {
        _options = options ?? new InMemoryInboxStoreOptions();
        _timeProvider = timeProvider ?? TimeProvider.System;

        if (_options.Capacity < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), _options.Capacity, "Capacity cannot be negative.");
        }

        if (_options.DefaultLeaseDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                _options.DefaultLeaseDuration,
                "Default lease duration must be greater than zero.");
        }
    }

    /// <summary>
    ///     Counts the envelopes currently stored, read under the store lock.
    /// </summary>
    /// <value>
    ///     The stored envelope count at the time of the call.
    /// </value>
    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _envelopes.Count;
            }
        }
    }

    /// <inheritdoc />
    public Task<RequeueResult> RequeueAsync(IReadOnlyList<Guid> messageIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messageIds);
        cancellationToken.ThrowIfCancellationRequested();

        if (messageIds.Count == 0)
        {
            return Task.FromResult(new RequeueResult(0, 0));
        }

        var requeued = 0;

        lock (_sync)
        {
            foreach (var messageId in messageIds)
            {
                if (RequeueDeadLetterIfNeeded(messageId))
                {
                    requeued++;
                }
            }
        }

        return Task.FromResult(new RequeueResult(messageIds.Count, requeued));
    }

    /// <inheritdoc />
    public Task<int> DeleteCompletedOlderThanAsync(DateTimeOffset olderThan, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            var toRemove = _envelopes.Values
                .Where(envelope => envelope.Status == InboxStatus.Completed &&
                                   (envelope.CompletedAt ?? envelope.CreatedAt) < olderThan)
                .Select(envelope => envelope.Id)
                .ToArray();

            foreach (var messageId in toRemove)
            {
                if (_envelopes.TryGetValue(messageId, out var envelope) &&
                    !string.IsNullOrWhiteSpace(envelope.IdempotencyKey))
                {
                    _idempotencyIndex.Remove(CreateScopeKey(envelope.TenantId, envelope.IdempotencyKey));
                }

                _envelopes.Remove(messageId);
            }

            return Task.FromResult(toRemove.Length);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<InboxStatus, int>> GetStatusCountsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            var counts = _envelopes.Values
                .GroupBy(envelope => envelope.Status)
                .ToDictionary(group => group.Key, group => group.Count());

            return Task.FromResult<IReadOnlyDictionary<InboxStatus, int>>(counts);
        }
    }

    /// <inheritdoc />
    public Task<StoreSchemaInfo> GetSchemaInfoAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(StoreSchemaInfo.ForLogicalStore("inbox", 1));
    }

    /// <inheritdoc />
    public Task<InboxMessagePage> QueryAsync(
        InboxMessageFilter filter,
        InboxMessagePageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);
        ValidatePageSize(pageRequest.PageSize);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            var query = ApplyFilter(_envelopes.Values, filter);
            query = ApplyCursor(query, pageRequest.Cursor);

            var ordered = query
                .OrderBy(envelope => envelope.CreatedAt)
                .ThenBy(envelope => envelope.Id)
                .Take(pageRequest.PageSize + 1)
                .ToList();

            return Task.FromResult(BuildPage(ordered, pageRequest.PageSize));
        }
    }

    /// <inheritdoc />
    public Task<int> PurgeAsync(InboxMessageFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            var toRemove = ApplyFilter(_envelopes.Values, filter)
                .Select(envelope => envelope.Id)
                .ToArray();

            foreach (var messageId in toRemove)
            {
                if (_envelopes.TryGetValue(messageId, out var envelope) &&
                    !string.IsNullOrWhiteSpace(envelope.IdempotencyKey))
                {
                    _idempotencyIndex.Remove(CreateScopeKey(envelope.TenantId, envelope.IdempotencyKey));
                }

                _envelopes.Remove(messageId);
            }

            return Task.FromResult(toRemove.Length);
        }
    }

    /// <inheritdoc />
    public Task<bool> RenewLeaseAsync(
        LeaseRenewalRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LeaseOwner);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.LeaseDuration, TimeSpan.Zero);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            if (!_envelopes.TryGetValue(request.MessageId, out var envelope) ||
                envelope.Status != InboxStatus.Processing ||
                !string.Equals(envelope.LeaseOwner, request.LeaseOwner, StringComparison.Ordinal) ||
                envelope.LeaseGeneration != request.LeaseGeneration)
            {
                return Task.FromResult(false);
            }

            _envelopes[request.MessageId] = envelope with { LeaseExpiresAt = request.RequestedExpiresAt };
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    public Task<bool> ReleaseLeaseAsync(
        LeaseReleaseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LeaseOwner);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            if (!_envelopes.TryGetValue(request.MessageId, out var envelope) ||
                envelope.Status != InboxStatus.Processing ||
                !string.Equals(envelope.LeaseOwner, request.LeaseOwner, StringComparison.Ordinal) ||
                envelope.LeaseGeneration != request.LeaseGeneration)
            {
                return Task.FromResult(false);
            }

            _envelopes[request.MessageId] = envelope.AsReleased();
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<InboxEnvelope>> LeasePendingAsync(
        InboxLeaseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.BatchSize, 0);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LeaseOwner);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.LeaseDuration, TimeSpan.Zero);
        cancellationToken.ThrowIfCancellationRequested();

        var now = ResolveLeaseClock(request);

        var leaseDuration = request.LeaseDuration;
        // Zero is rejected above, so the request value is always the effective lease.

        lock (_sync)
        {
            var leaseExpiresAt = now.Add(leaseDuration);
            var staleCutoff = now.Add(-leaseDuration);

            var leased = _envelopes.Values
                .Where(envelope => MatchesTenantFilter(request.TenantId, envelope.TenantId))
                .Where(envelope => IsAvailable(envelope, now, staleCutoff))
                .OrderBy(envelope => envelope.CreatedAt)
                .Take(request.BatchSize)
                // The relational stores stamp last_attempted_at in the lease statement itself, so the
                // in-memory store stamps it here to keep the three adapters answering the same question.
                .Select(envelope => envelope.AsLeased(request.LeaseOwner, leaseExpiresAt) with { LastAttemptedAt = now })
                .ToArray();

            foreach (var envelope in leased)
            {
                _envelopes[envelope.Id] = envelope;
            }

            return Task.FromResult<IReadOnlyList<InboxEnvelope>>(leased);
        }
    }

    /// <inheritdoc />
    public Task<PersistResult> PersistAsync(IReadOnlyList<InboxEnvelope> envelopes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelopes);
        cancellationToken.ThrowIfCancellationRequested();

        if (envelopes.Count == 0)
        {
            return Task.FromResult(PersistResult.Empty);
        }

        foreach (var envelope in envelopes)
        {
            if (envelope.Status is not (InboxStatus.Completed or InboxStatus.Failed or InboxStatus.DeadLettered))
            {
                throw new InvalidOperationException(
                    $"Envelope '{envelope.Id}' has unexpected status '{envelope.Status}' in PersistAsync. " +
                    "Only Completed, Failed, and DeadLettered are valid outcomes.");
            }
        }

        HashSet<Guid> persistedMessageIds;

        lock (_sync)
        {
            persistedMessageIds = [];

            foreach (var envelope in envelopes)
            {
                if (!TryPersistTerminal(envelope))
                {
                    continue;
                }

                persistedMessageIds.Add(envelope.Id);

                if (!string.IsNullOrWhiteSpace(envelope.IdempotencyKey))
                {
                    _idempotencyIndex[CreateScopeKey(envelope.TenantId, envelope.IdempotencyKey)] = envelope.Id;
                }
            }
        }

        var messageIds = envelopes.Select(envelope => envelope.Id).ToArray();
        return Task.FromResult(PersistResult.FromMessageIds(messageIds, persistedMessageIds));
    }

    /// <inheritdoc />
    public Task<InboxAppendResult> AddAsync(InboxEnvelope envelope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            return Task.FromResult(AddCore(envelope));
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<InboxAppendResult>> AddBatchAsync(
        IReadOnlyList<InboxEnvelope> envelopes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelopes);
        cancellationToken.ThrowIfCancellationRequested();

        if (envelopes.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<InboxAppendResult>>([]);
        }

        lock (_sync)
        {
            var stored = new InboxAppendResult[envelopes.Count];

            for (var index = 0; index < envelopes.Count; index++)
            {
                stored[index] = AddCore(envelopes[index]);
            }

            return Task.FromResult<IReadOnlyList<InboxAppendResult>>(stored);
        }
    }

    /// <summary>
    ///     Returns the stored envelope for a message identifier.
    /// </summary>
    /// <param name="messageId">Identifier of the envelope to return.</param>
    /// <returns>The stored envelope.</returns>
    /// <exception cref="KeyNotFoundException">No envelope with <paramref name="messageId" /> is stored.</exception>
    public InboxEnvelope Get(Guid messageId)
    {
        lock (_sync)
        {
            return GetRequired(messageId);
        }
    }

    /// <summary>
    ///     Returns a snapshot of all stored envelopes.
    /// </summary>
    /// <returns>All envelopes currently held by the store.</returns>
    public IReadOnlyList<InboxEnvelope> GetAll()
    {
        lock (_sync)
        {
            return _envelopes.Values.ToList();
        }
    }

    /// <summary>
    ///     Returns a snapshot of stored envelopes with a given status.
    /// </summary>
    /// <param name="status">Status an envelope must carry to be included.</param>
    /// <returns>All envelopes with the given status.</returns>
    public IReadOnlyList<InboxEnvelope> GetAll(InboxStatus status)
    {
        lock (_sync)
        {
            return _envelopes.Values.Where(envelope => envelope.Status == status).ToList();
        }
    }

    /// <summary>
    ///     Returns a snapshot of stored envelopes with a given contract name.
    /// </summary>
    /// <param name="contractName">Contract name an envelope must carry to be included.</param>
    /// <returns>All envelopes with the given contract name.</returns>
    /// <exception cref="ArgumentException"><paramref name="contractName" /> is <see langword="null" />, empty, or whitespace.</exception>
    public IReadOnlyList<InboxEnvelope> GetAll(string contractName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contractName);

        lock (_sync)
        {
            return _envelopes.Values.Where(envelope => envelope.ContractName == contractName).ToList();
        }
    }

    /// <summary>
    ///     Returns a snapshot of stored envelopes matching both a given status and contract name.
    /// </summary>
    /// <param name="status">Status an envelope must carry to be included.</param>
    /// <param name="contractName">Contract name an envelope must carry to be included.</param>
    /// <returns>All envelopes matching both values.</returns>
    /// <exception cref="ArgumentException"><paramref name="contractName" /> is <see langword="null" />, empty, or whitespace.</exception>
    public IReadOnlyList<InboxEnvelope> GetAll(InboxStatus status, string contractName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contractName);

        lock (_sync)
        {
            return _envelopes.Values
                .Where(envelope => envelope.Status == status && envelope.ContractName == contractName)
                .ToList();
        }
    }

    /// <summary>
    ///     Removes every stored envelope and idempotency entry, so a test can start from an empty store.
    /// </summary>
    public void Clear()
    {
        lock (_sync)
        {
            _envelopes.Clear();
            _idempotencyIndex.Clear();
        }
    }

    private DateTimeOffset ResolveLeaseClock(InboxLeaseRequest request)
    {
        return request.Now == default ? _timeProvider.GetUtcNow() : request.Now;
    }

    private InboxEnvelope GetRequired(Guid messageId)
    {
        return _envelopes[messageId];
    }

    private bool RequeueDeadLetterIfNeeded(Guid messageId)
    {
        if (!_envelopes.TryGetValue(messageId, out var envelope) || envelope.Status != InboxStatus.DeadLettered)
        {
            return false;
        }

        _envelopes[messageId] = envelope.AsRequeued();
        return true;
    }

    private static bool MatchesTenantFilter(string? requestedTenantId, string? storedTenantId)
    {
        return requestedTenantId is null ||
               string.Equals(
                   DurableTenantId.Normalize(storedTenantId),
                   DurableTenantId.Normalize(requestedTenantId),
                   StringComparison.Ordinal);
    }

    private static bool IsAvailable(InboxEnvelope envelope, DateTimeOffset now, DateTimeOffset staleCutoff)
    {
        return envelope.Status is InboxStatus.Pending or InboxStatus.Failed &&
               (envelope.VisibleAfter is null || envelope.VisibleAfter <= now) ||
               envelope is { Status: InboxStatus.Processing, LeaseExpiresAt: not null } &&
               envelope.LeaseExpiresAt <= now ||
               envelope is { Status: InboxStatus.Processing, LeaseExpiresAt: null } &&
               envelope.CreatedAt < staleCutoff;
    }

    private static IEnumerable<InboxEnvelope> ApplyFilter(
        IEnumerable<InboxEnvelope> source,
        InboxMessageFilter filter)
    {
        if (filter.MessageId is not null)
        {
            source = source.Where(envelope => envelope.Id == filter.MessageId);
        }

        if (filter.MessageIds is { Count: > 0 })
        {
            var messageIds = filter.MessageIds.ToHashSet();
            source = source.Where(envelope => messageIds.Contains(envelope.Id));
        }

        if (filter.Statuses is { Count: > 0 })
        {
            var statuses = filter.Statuses.ToHashSet();
            source = source.Where(envelope => statuses.Contains(envelope.Status));
        }

        if (!string.IsNullOrWhiteSpace(filter.ContractName))
        {
            source = source.Where(envelope => envelope.ContractName == filter.ContractName);
        }

        if (!string.IsNullOrWhiteSpace(filter.CorrelationId))
        {
            source = source.Where(envelope => envelope.CorrelationId == filter.CorrelationId);
        }

        if (!string.IsNullOrWhiteSpace(filter.CausationId))
        {
            source = source.Where(envelope => envelope.CausationId == filter.CausationId);
        }

        if (filter.TenantId is not null)
        {
            var tenantId = DurableTenantId.Normalize(filter.TenantId);
            source = source.Where(envelope =>
                string.Equals(DurableTenantId.Normalize(envelope.TenantId), tenantId, StringComparison.Ordinal));
        }

        if (filter.CreatedAfter is not null)
        {
            source = source.Where(envelope => envelope.CreatedAt >= filter.CreatedAfter);
        }

        if (filter.CreatedBefore is not null)
        {
            source = source.Where(envelope => envelope.CreatedAt <= filter.CreatedBefore);
        }

        return source;
    }

    private static IEnumerable<InboxEnvelope> ApplyCursor(IEnumerable<InboxEnvelope> source, string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return source;
        }

        if (!InboxMessagePageCursor.TryDecode(cursor, out var cursorCreatedAt, out var cursorMessageId))
        {
            throw new ArgumentException("The cursor is invalid.", nameof(cursor));
        }

        return source.Where(envelope =>
            envelope.CreatedAt > cursorCreatedAt ||
            envelope.CreatedAt == cursorCreatedAt && envelope.Id.CompareTo(cursorMessageId) > 0);
    }

    private static InboxMessagePage BuildPage(List<InboxEnvelope> ordered, int pageSize)
    {
        var hasMore = ordered.Count > pageSize;
        var items = hasMore ? ordered.Take(pageSize).ToList() : ordered;

        var nextCursor = hasMore
            ? InboxMessagePageCursor.Encode(items[^1].CreatedAt, items[^1].Id)
            : null;

        return new InboxMessagePage(items, hasMore, nextCursor);
    }

    private static void ValidatePageSize(int pageSize)
    {
        if (pageSize <= 0 || pageSize > InboxMessagePageRequest.MaxPageSize)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pageSize),
                pageSize,
                $"Page size must be between 1 and {InboxMessagePageRequest.MaxPageSize}.");
        }
    }

    private InboxAppendResult AddCore(InboxEnvelope envelope)
    {
        if (_envelopes.TryGetValue(envelope.Id, out var existingById))
        {
            ThrowIfCrossTenantMessageIdMatch(envelope, existingById);
            ThrowIfStrictConflict(envelope, existingById);
            return new InboxAppendResult(existingById, InboxAcceptOutcome.AlreadyAccepted);
        }

        if (!string.IsNullOrWhiteSpace(envelope.IdempotencyKey) &&
            _idempotencyIndex.TryGetValue(CreateScopeKey(envelope.TenantId, envelope.IdempotencyKey), out var existingId) &&
            _envelopes.TryGetValue(existingId, out var existingByKey))
        {
            ThrowIfStrictConflict(envelope, existingByKey);
            return new InboxAppendResult(existingByKey, InboxAcceptOutcome.AlreadyAccepted);
        }

        if (_options.Capacity > 0 && _envelopes.Count >= _options.Capacity)
        {
            throw new InboxStorageException(
                $"The in-memory inbox store reached its capacity of {_options.Capacity} commands.");
        }

        _envelopes[envelope.Id] = envelope;

        if (!string.IsNullOrWhiteSpace(envelope.IdempotencyKey))
        {
            _idempotencyIndex[CreateScopeKey(envelope.TenantId, envelope.IdempotencyKey)] = envelope.Id;
        }

        return new InboxAppendResult(envelope, InboxAcceptOutcome.Accepted);
    }

    private bool TryPersistTerminal(InboxEnvelope envelope)
    {
        if (!_envelopes.TryGetValue(envelope.Id, out var existing))
        {
            return false;
        }

        if (envelope.Status is InboxStatus.Completed or InboxStatus.Failed or InboxStatus.DeadLettered)
        {
            if (existing.Status != InboxStatus.Processing ||
                !string.Equals(existing.LeaseOwner, envelope.LeaseOwner, StringComparison.Ordinal) ||
                existing.LeaseGeneration != envelope.LeaseGeneration)
            {
                return false;
            }
        }

        _envelopes[envelope.Id] = ClearLeaseWhenTerminal(envelope);
        return true;
    }

    private InboxEnvelope ClearLeaseWhenTerminal(InboxEnvelope envelope)
    {
        if (envelope.Status is InboxStatus.Completed or InboxStatus.Failed or InboxStatus.DeadLettered)
        {
            return envelope with
            {
                LeaseOwner = null,
                LeaseExpiresAt = null,
                CompletedAt = envelope.Status == InboxStatus.Completed
                    ? envelope.CompletedAt ?? _timeProvider.GetUtcNow()
                    : envelope.CompletedAt
            };
        }

        return envelope;
    }

    /// <summary>
    ///     Throws when a message identifier already exists for another tenant.
    /// </summary>
    /// <param name="envelope">The envelope attempted for insert.</param>
    /// <param name="existing">The stored envelope that conflicts with the attempt.</param>
    /// <remarks>
    ///     The message identifier lookup is global while the idempotency-key index is tenant-scoped, so only an
    ///     identifier match can span tenants. Returning the foreign row would expose its metadata and silently drop
    ///     the second tenant's message, so a cross-tenant identifier hit is always a conflict, regardless of the
    ///     configured conflict mode.
    /// </remarks>
    private static void ThrowIfCrossTenantMessageIdMatch(InboxEnvelope envelope, InboxEnvelope existing)
    {
        if (!string.Equals(
                DurableTenantId.Normalize(envelope.TenantId),
                DurableTenantId.Normalize(existing.TenantId),
                StringComparison.Ordinal))
        {
            throw new IdempotencyConflictException(
                $"An inbox message with message id '{envelope.Id}' already exists for another tenant.");
        }
    }

    private static void ThrowIfStrictConflict(InboxEnvelope envelope, InboxEnvelope existing)
    {
        if (envelope.IdempotencyConflictMode != IdempotencyConflictMode.Strict)
        {
            return;
        }

        if (envelope.Id == existing.Id &&
            envelope.ContractVersion == existing.ContractVersion &&
            string.Equals(envelope.ContractName, existing.ContractName, StringComparison.Ordinal) &&
            string.Equals(envelope.Payload, existing.Payload, StringComparison.Ordinal) &&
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
            $"An inbox message with idempotency key '{envelope.IdempotencyKey}' or message id '{envelope.Id}' already exists.");
    }
}
