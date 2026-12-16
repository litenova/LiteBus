using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Inbox.Abstractions;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore.Leasing;
using LiteBus.Storage.EntityFrameworkCore.Stores;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Inbox.Storage.EntityFrameworkCore;

/// <summary>
///     Entity Framework Core inbox store that implements writer, lease, and state roles.
/// </summary>
/// <remarks>
///     <para>
///         Relational providers use provider-specific skip-locked lease SQL for PostgreSQL, SQL Server, and MySQL.
///         The in-memory and SQLite providers use a process-wide lock with translatable queries and the same
///         visibility rules so unit tests and local SQLite deployments can run without skip-locked SQL.
///     </para>
///     <para>
///         Applications own the <see cref="DbContext" /> and migrations. Call
///         <see cref="InboxEntityFrameworkCoreModelExtensions.GetModelBuilderConfiguration" /> from
///         <c>OnModelCreating</c> to align schema with this store.
///     </para>
///     <para>
///         The default <see cref="IInboxStore" /> registration creates a <see cref="DbContext" /> per store call through
///         <see cref="IDbContextFactory{TContext}" /> and commits inbox rows immediately inside
///         <see cref="AddAsync(InboxEnvelope, CancellationToken)" />. To
///         participate in the caller's unit of work, call
///         <see cref="UseExistingDbContext{TContext}(TContext)" /> or stage envelopes with
///         <see cref="LiteBusInboxSaveChangesInterceptor" /> before <c>SaveChanges</c>.
///     </para>
/// </remarks>
public sealed class EfCoreInboxStore :
    IInboxProcessingStore,
    IInboxOperationsStore,
    ITransactionalInboxStore,
    IAsyncDisposable
{
    /// <summary>
    ///     Resolves a database context for direct factory construction used in tests.
    /// </summary>
    private readonly Func<CancellationToken, Task<IInboxDbContext>>? _contextFactory;

    /// <summary>
    ///     Creates and owns database contexts for store operations registered through the EF Core adapter.
    /// </summary>
    private readonly IEfCoreInboxDbContextFactory? _operationContextFactory;

    /// <summary>
    ///     The existing database context used when callers need to participate in an outer transaction.
    /// </summary>
    private readonly IInboxDbContext? _existingContext;

    /// <summary>
    ///     Serializes in-memory inbox leasing across all store instances in the current process.
    /// </summary>
    private static readonly SemaphoreSlim InMemoryLeaseLock = new(1, 1);

    /// <summary>
    ///     Store options that define schema and table names for raw SQL leasing.
    /// </summary>
    private readonly EntityFrameworkCoreInboxStoreOptions _options;

    /// <summary>
    ///     Gets a value indicating whether add operations call
    ///     <see cref="DbContext.SaveChangesAsync(System.Threading.CancellationToken)" /> immediately.
    /// </summary>
    private readonly bool _saveChangesOnAdd = true;

    /// <summary>
    ///     The clock used for lease visibility and fallback terminal timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Whether an explicit <see cref="TimeProvider" /> was supplied instead of reading the database clock.
    /// </summary>
    private readonly bool _useExplicitClock;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreInboxStore" /> class using an EF Core context factory.
    /// </summary>
    /// <param name="operationContextFactory">The factory that creates one database context per store operation.</param>
    /// <param name="options">The store options.</param>
    /// <param name="timeProvider">
    ///     Optional clock for deterministic lease visibility and fallback terminal timestamps; when
    ///     <see langword="null" /> or <see cref="TimeProvider.System" />, relational providers read the authoritative
    ///     database clock.
    /// </param>
    internal EfCoreInboxStore(
        IEfCoreInboxDbContextFactory operationContextFactory,
        EntityFrameworkCoreInboxStoreOptions options,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(operationContextFactory);
        ArgumentNullException.ThrowIfNull(options);
        _operationContextFactory = operationContextFactory;
        _options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _useExplicitClock = timeProvider is not null && !ReferenceEquals(timeProvider, TimeProvider.System);
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreInboxStore" /> class using a custom context factory.
    /// </summary>
    /// <param name="contextFactory">
    ///     A factory that returns the context for one store operation. The store does not dispose the returned context:
    ///     the caller owns it, whether the factory returns one shared context or a new one per call. A factory that
    ///     creates a new context per call must track and dispose those contexts itself; the storage module registration
    ///     avoids this by creating and disposing one context per operation through <c>IDbContextFactory</c>.
    /// </param>
    /// <param name="options">The store options.</param>
    /// <param name="timeProvider">
    ///     Optional clock for deterministic lease visibility and fallback terminal timestamps; when
    ///     <see langword="null" /> or <see cref="TimeProvider.System" />, relational providers read the authoritative
    ///     database clock.
    /// </param>
    public EfCoreInboxStore(
        Func<CancellationToken, Task<IInboxDbContext>> contextFactory,
        EntityFrameworkCoreInboxStoreOptions options,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);

        _contextFactory = contextFactory;
        ArgumentNullException.ThrowIfNull(options);

        _options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _useExplicitClock = timeProvider is not null && !ReferenceEquals(timeProvider, TimeProvider.System);
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreInboxStore" /> class bound to an existing context.
    /// </summary>
    /// <param name="context">The existing inbox database context.</param>
    /// <param name="options">The store options.</param>
    /// <param name="saveChangesOnAdd">
    ///     <see langword="true" /> to call <see cref="DbContext.SaveChangesAsync(System.Threading.CancellationToken)" />
    ///     inside
    ///     <see cref="AddAsync(InboxEnvelope, CancellationToken)" />; otherwise, <see langword="false" />.
    /// </param>
    /// <param name="timeProvider">Optional clock propagated from the owning store instance.</param>
    private EfCoreInboxStore(
        IInboxDbContext context,
        EntityFrameworkCoreInboxStoreOptions options,
        bool saveChangesOnAdd,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        _existingContext = context;
        ArgumentNullException.ThrowIfNull(options);

        _options = options;
        _saveChangesOnAdd = saveChangesOnAdd;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _useExplicitClock = timeProvider is not null && !ReferenceEquals(timeProvider, TimeProvider.System);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public Task<RequeueResult> RequeueAsync(IReadOnlyList<Guid> messageIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messageIds);

        return ExecuteAsync(async (context, token) =>
        {
            if (messageIds.Count == 0)
            {
                return new RequeueResult(0, 0);
            }

            var deadLettered = context.InboxMessages.Where(message => message.Status == InboxStatus.DeadLettered);
            var candidates = EfCoreCollectionParameters.UseSingleParameter(context)
                ? deadLettered.Where(message => EF.Parameter(messageIds).Contains(message.Id))
                : deadLettered.Where(message => messageIds.Contains(message.Id));

            var entities = await candidates
                .ToListAsync(token)
                .ConfigureAwait(false);

            foreach (var entity in entities)
            {
                ApplyMutableState(entity, ToEnvelope(entity).AsRequeued());
            }

            if (entities.Count > 0)
            {
                await SaveChangesAsync(context, token).ConfigureAwait(false);
            }

            return new RequeueResult(messageIds.Count, entities.Count);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<int> DeleteCompletedOlderThanAsync(DateTimeOffset olderThan, CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(async (context, token) =>
        {
            if (context is not DbContext dbContext)
            {
                throw new InvalidOperationException("Retention cleanup requires a DbContext-backed inbox database context.");
            }

            var query = dbContext.Set<InboxMessageEntity>()
                .Where(message => message.Status == InboxStatus.Completed &&
                                  (message.CompletedAt ?? message.CreatedAt) < olderThan);

            return await EfCoreDurableStoreOperations.DeleteMatchingAsync(dbContext, query, token)
                .ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<InboxStatus, int>> GetStatusCountsAsync(CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(async (context, token) =>
        {
            var counts = await context.InboxMessages
                .GroupBy(message => message.Status)
                .Select(group => new { Status = group.Key, Count = group.Count() })
                .ToListAsync(token)
                .ConfigureAwait(false);

            return (IReadOnlyDictionary<InboxStatus, int>) counts.ToDictionary(
                entry => entry.Status,
                entry => entry.Count);
        }, cancellationToken);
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

        return ExecuteAsync(async (context, token) =>
        {
            var query = ApplyFilter(context.InboxMessages.AsQueryable(), filter, EfCoreCollectionParameters.UseSingleParameter(context));
            query = ApplyCursor(query, pageRequest.Cursor);

            var entities = await query
                .OrderBy(message => message.CreatedAt)
                .ThenBy(message => message.Id)
                .Take(pageRequest.PageSize + 1)
                .ToListAsync(token)
                .ConfigureAwait(false);

            return BuildPage(entities.Select(ToEnvelope).ToList(), pageRequest.PageSize);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<int> PurgeAsync(InboxMessageFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        return ExecuteAsync(async (context, token) =>
        {
            if (context is not DbContext dbContext)
            {
                throw new InvalidOperationException("Purge requires a DbContext-backed inbox database context.");
            }

            var query = ApplyFilter(context.InboxMessages.AsQueryable(), filter, EfCoreCollectionParameters.UseSingleParameter(context));
            return await EfCoreDurableStoreOperations.DeleteMatchingAsync(dbContext, query, token)
                .ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<bool> RenewLeaseAsync(
        LeaseRenewalRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LeaseOwner);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.LeaseDuration, TimeSpan.Zero);

        return ExecuteAsync(async (context, token) =>
        {
            if (context is not DbContext dbContext)
            {
                throw new InvalidOperationException("Lease renewal requires a DbContext-backed inbox database context.");
            }

            var provider = EfCoreProviderResolver.Resolve(dbContext, _options.LeaseProvider);
            DateTimeOffset expiresAt;

            if (_useExplicitClock)
            {
                expiresAt = _timeProvider.GetUtcNow().Add(request.LeaseDuration);
            }
            else if (provider == EfCoreStorageProvider.InMemory)
            {
                expiresAt = request.RequestedExpiresAt;
            }
            else
            {
                expiresAt = (await EfCoreDatabaseClock.GetUtcNowAsync(dbContext, provider, token).ConfigureAwait(false))
                    .Add(request.LeaseDuration);
            }

            var renewalQuery = dbContext.Set<InboxMessageEntity>()
                .Where(message =>
                    message.Id == request.MessageId &&
                    message.Status == InboxStatus.Processing &&
                    message.LeaseOwner == request.LeaseOwner &&
                    message.LeaseGeneration == request.LeaseGeneration);

            return await EfCoreDurableStoreOperations.ExecuteUpdateOrTrackAsync(
                dbContext,
                () => renewalQuery.ExecuteUpdateAsync(
                    setters => setters.SetProperty(message => message.LeaseExpiresAt, expiresAt),
                    token),
                renewalQuery,
                entity => entity.LeaseExpiresAt = expiresAt,
                token).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<bool> ReleaseLeaseAsync(
        LeaseReleaseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LeaseOwner);

        return ExecuteAsync(async (context, token) =>
        {
            if (context is not DbContext dbContext)
            {
                throw new InvalidOperationException("Lease release requires a DbContext-backed inbox database context.");
            }

            var releaseQuery = dbContext.Set<InboxMessageEntity>()
                .Where(message =>
                    message.Id == request.MessageId &&
                    message.Status == InboxStatus.Processing &&
                    message.LeaseOwner == request.LeaseOwner &&
                    message.LeaseGeneration == request.LeaseGeneration);

            return await EfCoreDurableStoreOperations.ExecuteUpdateOrTrackAsync(
                dbContext,
                () => releaseQuery.ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(
                            message => message.Status,
                            message => message.LastError == null ? InboxStatus.Pending : InboxStatus.Failed)
                        .SetProperty(message => message.LeaseOwner, (string?) null)
                        .SetProperty(message => message.LeaseExpiresAt, (DateTimeOffset?) null)
                        .SetProperty(
                            message => message.AttemptCount,
                            message => message.AttemptCount > 0 ? message.AttemptCount - 1 : 0),
                    token),
                releaseQuery,
                entity =>
                {
                    entity.Status = entity.LastError == null ? InboxStatus.Pending : InboxStatus.Failed;
                    entity.LeaseOwner = null;
                    entity.LeaseExpiresAt = null;
                    entity.AttemptCount = Math.Max(0, entity.AttemptCount - 1);
                },
                token).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<InboxEnvelope>> LeasePendingAsync(
        InboxLeaseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.BatchSize, 0);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LeaseOwner);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.LeaseDuration, TimeSpan.Zero);

        return await ExecuteAsync(async (context, token) =>
        {
            if (context is not DbContext dbContext)
            {
                throw new InvalidOperationException("Leasing requires a DbContext-backed inbox database context.");
            }

            var provider = EfCoreProviderResolver.Resolve(dbContext, _options.LeaseProvider);

            if (provider == EfCoreStorageProvider.InMemory)
            {
                var inMemoryRequest = _useExplicitClock
                    ? request with { Now = _timeProvider.GetUtcNow() }
                    : request;
                return await LeasePendingInMemoryAsync(context, inMemoryRequest, token).ConfigureAwait(false);
            }

            DateTimeOffset now;

            if (_useExplicitClock)
            {
                now = _timeProvider.GetUtcNow();
            }
            else
            {
                now = await EfCoreDatabaseClock.GetUtcNowAsync(dbContext, provider, token).ConfigureAwait(false);
            }

            var databaseRequest = request with { Now = now };

            if (provider == EfCoreStorageProvider.Sqlite)
            {
                return await LeasePendingSqliteAsync(dbContext, context, databaseRequest, token).ConfigureAwait(false);
            }

            return await LeasePendingRelationalAsync(dbContext, provider, databaseRequest, token).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<PersistResult> PersistAsync(IReadOnlyList<InboxEnvelope> envelopes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelopes);

        if (envelopes.Count == 0)
        {
            return Task.FromResult(PersistResult.Empty);
        }

        return ExecuteAsync(async (context, token) =>
        {
            List<InboxEnvelope>? completed = null;
            List<InboxEnvelope>? failed = null;
            List<InboxEnvelope>? deadLettered = null;

            foreach (var envelope in envelopes)
            {
                switch (envelope.Status)
                {
                    case InboxStatus.Completed:
                        (completed ??= []).Add(envelope);
                        break;

                    case InboxStatus.Failed:
                        (failed ??= []).Add(envelope);
                        break;

                    case InboxStatus.DeadLettered:
                        (deadLettered ??= []).Add(envelope);
                        break;

                    default:
                        throw new InvalidOperationException(
                            $"Envelope '{envelope.Id}' has unexpected status '{envelope.Status}' in PersistAsync. " +
                            "Only Completed, Failed, and DeadLettered are valid outcomes.");
                }
            }

            var persistedMessageIds = new HashSet<Guid>();

            if (completed is not null)
            {
                persistedMessageIds.UnionWith(await ApplyCompletedAsync(context, completed, token).ConfigureAwait(false));
            }

            if (failed is not null)
            {
                persistedMessageIds.UnionWith(await ApplyFailedAsync(context, failed, token).ConfigureAwait(false));
            }

            if (deadLettered is not null)
            {
                persistedMessageIds.UnionWith(
                    await ApplyDeadLetteredAsync(context, deadLettered, token).ConfigureAwait(false));
            }

            if (persistedMessageIds.Count > 0 &&
                context is DbContext trackedContext &&
                trackedContext.ChangeTracker.HasChanges())
            {
                await SaveChangesAsync(context, token).ConfigureAwait(false);
            }

            var messageIds = envelopes.Select(envelope => envelope.Id).ToArray();
            var appliedCount = messageIds.Count(persistedMessageIds.Contains);
            return PersistResult.FromOutcome(appliedCount, messageIds.Length - appliedCount);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<InboxAppendResult> AddAsync(InboxEnvelope envelope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        return await ExecuteAsync(async (context, token) =>
        {
            var local = FindLocalEntity(context, envelope.Id, envelope.TenantId, envelope.IdempotencyKey);

            if (local is not null)
            {
                ThrowIfCrossTenantMessageIdMatch(envelope, local);
                ThrowIfStrictConflict(envelope, local);
                return new InboxAppendResult(ToEnvelope(local), InboxAcceptOutcome.AlreadyAccepted);
            }

            var existing = await FindExistingEntityAsync(
                    context,
                    envelope.Id,
                    envelope.TenantId,
                    envelope.IdempotencyKey,
                    token)
                .ConfigureAwait(false);

            if (existing is not null)
            {
                ThrowIfCrossTenantMessageIdMatch(envelope, existing);
                ThrowIfStrictConflict(envelope, existing);
                return new InboxAppendResult(ToEnvelope(existing), InboxAcceptOutcome.AlreadyAccepted);
            }

            var entity = ToEntity(envelope);
            context.InboxMessages.Add(entity);

            if (!_saveChangesOnAdd)
            {
                return new InboxAppendResult(ToEnvelope(entity), InboxAcceptOutcome.Accepted);
            }

            try
            {
                await SaveChangesAsync(context, token).ConfigureAwait(false);
                await ReloadEntityAsync(context, entity, token).ConfigureAwait(false);
                return new InboxAppendResult(ToEnvelope(entity), InboxAcceptOutcome.Accepted);
            }
            catch (DbUpdateException)
            {
                DetachFailedInsert(context, entity);

                var stored = await FindExistingEntityAsync(
                        context,
                        envelope.Id,
                        envelope.TenantId,
                        envelope.IdempotencyKey,
                        token)
                    .ConfigureAwait(false);

                if (stored is null)
                {
                    throw;
                }

                ThrowIfCrossTenantMessageIdMatch(envelope, stored);
                ThrowIfStrictConflict(envelope, stored);
                return new InboxAppendResult(ToEnvelope(stored), InboxAcceptOutcome.AlreadyAccepted);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<InboxAppendResult>> AddBatchAsync(
        IReadOnlyList<InboxEnvelope> envelopes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelopes);

        if (envelopes.Count == 0)
        {
            return [];
        }

        return await ExecuteAsync(async (context, token) =>
        {
            var results = new InboxAppendResult[envelopes.Count];
            var pending = new List<(int Index, InboxEnvelope Envelope)>([]);
            var seenIds = new Dictionary<Guid, InboxEnvelope>();
            var seenIdempotencyKeys = new Dictionary<string, InboxEnvelope>(StringComparer.Ordinal);
            var pendingIds = new Dictionary<Guid, int>();
            var pendingIdempotencyKeys = new Dictionary<string, int>(StringComparer.Ordinal);
            var pendingAliases = new Dictionary<int, int>();

            for (var index = 0; index < envelopes.Count; index++)
            {
                var envelope = envelopes[index];

                if (seenIds.TryGetValue(envelope.Id, out var duplicateById))
                {
                    ThrowIfCrossTenantMessageIdMatch(envelope, duplicateById);
                    ThrowIfStrictConflict(envelope, duplicateById);
                    results[index] = new InboxAppendResult(duplicateById, InboxAcceptOutcome.AlreadyAccepted);
                    continue;
                }

                if (EfCoreIdempotencyResolution.TryGetBatchDuplicate(
                        seenIdempotencyKeys,
                        envelope,
                        envelope => envelope.TenantId,
                        envelope => envelope.IdempotencyKey,
                    out var duplicateByKey))
                {
                    ThrowIfStrictConflict(envelope, duplicateByKey);
                    results[index] = new InboxAppendResult(duplicateByKey, InboxAcceptOutcome.AlreadyAccepted);
                    continue;
                }

                var local = FindLocalEntity(context, envelope.Id, envelope.TenantId, envelope.IdempotencyKey);

                if (local is not null)
                {
                    ThrowIfCrossTenantMessageIdMatch(envelope, local);
                    ThrowIfStrictConflict(envelope, local);
                    results[index] = new InboxAppendResult(ToEnvelope(local), InboxAcceptOutcome.AlreadyAccepted);
                    RememberBatchResult(seenIds, seenIdempotencyKeys, envelope, results[index].Envelope);
                    continue;
                }

                var existing = await FindExistingEntityAsync(
                        context,
                        envelope.Id,
                        envelope.TenantId,
                        envelope.IdempotencyKey,
                        token)
                    .ConfigureAwait(false);

                if (existing is not null)
                {
                    ThrowIfCrossTenantMessageIdMatch(envelope, existing);
                    ThrowIfStrictConflict(envelope, existing);
                    results[index] = new InboxAppendResult(ToEnvelope(existing), InboxAcceptOutcome.AlreadyAccepted);
                    RememberBatchResult(seenIds, seenIdempotencyKeys, envelope, results[index].Envelope);
                    continue;
                }

                if (pendingIds.TryGetValue(envelope.Id, out var pendingIdSourceIndex))
                {
                    ThrowIfCrossTenantMessageIdMatch(envelope, envelopes[pendingIdSourceIndex]);
                    ThrowIfStrictConflict(envelope, envelopes[pendingIdSourceIndex]);
                    pendingAliases[index] = pendingIdSourceIndex;
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(envelope.IdempotencyKey) &&
                    pendingIdempotencyKeys.TryGetValue(
                        EfCoreIdempotencyResolution.CreateScopeKey(envelope.TenantId, envelope.IdempotencyKey),
                        out var sourceIndex))
                {
                    if (envelope.IdempotencyConflictMode == IdempotencyConflictMode.Strict &&
                        envelopes[sourceIndex].Id != envelope.Id)
                    {
                        throw new IdempotencyConflictException(
                            $"An inbox message with idempotency key '{envelope.IdempotencyKey}' already exists in the batch.");
                    }

                    pendingAliases[index] = sourceIndex;
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(envelope.IdempotencyKey))
                {
                    pendingIdempotencyKeys[
                        EfCoreIdempotencyResolution.CreateScopeKey(envelope.TenantId, envelope.IdempotencyKey)] = index;
                }

                pendingIds[envelope.Id] = index;
                pending.Add((index, envelope));
            }

            if (pending.Count == 0)
            {
                return results;
            }

            var entities = pending.Select(entry => ToEntity(entry.Envelope)).ToList();
            context.InboxMessages.AddRange(entities);

            void ApplyPendingResults()
            {
                for (var index = 0; index < pending.Count; index++)
                {
                    var stored = ToEnvelope(entities[index]);
                    results[pending[index].Index] = new InboxAppendResult(stored, InboxAcceptOutcome.Accepted);
                    RememberBatchResult(seenIds, seenIdempotencyKeys, pending[index].Envelope, stored);
                }

                foreach (var (duplicateIndex, sourceIndex) in pendingAliases)
                {
                    results[duplicateIndex] = new InboxAppendResult(
                        results[sourceIndex].Envelope,
                        InboxAcceptOutcome.AlreadyAccepted);
                }
            }

            if (!_saveChangesOnAdd)
            {
                ApplyPendingResults();
                return results;
            }

            try
            {
                await SaveChangesAsync(context, token).ConfigureAwait(false);

                for (var index = 0; index < pending.Count; index++)
                {
                    await ReloadEntityAsync(context, entities[index], token).ConfigureAwait(false);
                }

                ApplyPendingResults();
            }
            catch (DbUpdateException)
            {
                foreach (var entity in entities)
                {
                    DetachFailedInsert(context, entity);
                }

                var missing = new List<(int Index, InboxEnvelope Envelope)>(pending.Count);

                foreach (var (index, envelope) in pending)
                {
                    var stored = await FindExistingEntityAsync(
                            context,
                            envelope.Id,
                            envelope.TenantId,
                            envelope.IdempotencyKey,
                            token)
                        .ConfigureAwait(false);

                    if (stored is null)
                    {
                        missing.Add((index, envelope));
                        continue;
                    }

                    ThrowIfCrossTenantMessageIdMatch(envelope, stored);
                    results[index] = new InboxAppendResult(ToEnvelope(stored), InboxAcceptOutcome.AlreadyAccepted);
                    RememberBatchResult(seenIds, seenIdempotencyKeys, envelope, results[index].Envelope);
                }

                if (missing.Count > 0)
                {
                    await ReinsertMissingAsync(
                            context,
                            missing,
                            results,
                            seenIds,
                            seenIdempotencyKeys,
                            token)
                        .ConfigureAwait(false);
                }

                foreach (var (duplicateIndex, sourceIndex) in pendingAliases)
                {
                    results[duplicateIndex] = new InboxAppendResult(
                        results[sourceIndex].Envelope,
                        InboxAcceptOutcome.AlreadyAccepted);
                }
            }

            return results;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Returns a store instance that writes through an existing application <see cref="DbContext" />.
    /// </summary>
    /// <typeparam name="TContext">The concrete context type.</typeparam>
    /// <param name="context">The existing context that owns the ambient transaction.</param>
    /// <returns>
    ///     A store bound to <paramref name="context" /> where <see cref="AddAsync(InboxEnvelope, CancellationToken)" />
    ///     stages inserts and defers commit to the caller's <c>SaveChanges</c> call.
    /// </returns>
    public ITransactionalInboxStore UseExistingDbContext<TContext>(TContext context)
        where TContext : DbContext, IInboxDbContext
    {
        ArgumentNullException.ThrowIfNull(context);
        return new EfCoreInboxStore(context, _options, false, _timeProvider);
    }

    /// <summary>
    ///     Applies completed status for one or more envelopes.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="envelopes">The completed envelopes to persist.</param>
    /// <param name="cancellationToken">A token that cancels the update.</param>
    /// <returns>The message identifiers updated under the lease guard.</returns>
    private async Task<HashSet<Guid>> ApplyCompletedAsync(
        IInboxDbContext context,
        IReadOnlyList<InboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        if (context is not DbContext dbContext)
        {
            throw new InvalidOperationException("Terminal persist requires a DbContext-backed inbox database context.");
        }

        if (!EfCoreBulkUpdateCapabilities.SupportsExecuteUpdate(dbContext))
        {
            return await ApplyCompletedTrackedAsync(context, envelopes, cancellationToken).ConfigureAwait(false);
        }

        var persistedMessageIds = new HashSet<Guid>();

        foreach (var envelope in envelopes)
        {
            var completedAt = envelope.CompletedAt ?? _timeProvider.GetUtcNow();

            var affected = await dbContext.Set<InboxMessageEntity>()
                .Where(message =>
                    message.Id == envelope.Id &&
                    message.Status == InboxStatus.Processing &&
                    message.LeaseOwner == envelope.LeaseOwner &&
                    message.LeaseGeneration == envelope.LeaseGeneration)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(message => message.Status, InboxStatus.Completed)
                        .SetProperty(message => message.LeaseOwner, (string?) null)
                        .SetProperty(message => message.LeaseExpiresAt, (DateTimeOffset?) null)
                        .SetProperty(message => message.LastLeaseOwner, envelope.LeaseOwner)
                        .SetProperty(message => message.LastError, (string?) null)
                        .SetProperty(message => message.ErrorType, (string?) null)
                        .SetProperty(message => message.CompletedAt, completedAt),
                    cancellationToken)
                .ConfigureAwait(false);

            if (affected > 0)
            {
                persistedMessageIds.Add(envelope.Id);
            }
        }

        return persistedMessageIds;
    }

    /// <summary>
    ///     Applies completed status using tracked entities for providers without bulk update support.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="envelopes">The completed envelopes to persist.</param>
    /// <param name="cancellationToken">A token that cancels the update.</param>
    /// <returns>The message identifiers updated under the lease guard.</returns>
    /// <remarks>
    ///     Each row saves separately so a re-lease committed after the tracked load skips only that row through the
    ///     lease-generation concurrency token instead of failing the whole batch.
    /// </remarks>
    private async Task<HashSet<Guid>> ApplyCompletedTrackedAsync(
        IInboxDbContext context,
        IReadOnlyList<InboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        var envelopeById = envelopes.ToDictionary(envelope => envelope.Id);

        var entities = await context.InboxMessages
            .Where(message => envelopeById.Keys.Contains(message.Id))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var persistedMessageIds = new HashSet<Guid>();

        foreach (var entity in entities)
        {
            var source = envelopeById[entity.Id];

            if (!CanApplyInFlightTerminalState(entity, source))
            {
                continue;
            }

            ApplyMutableState(entity, source.Status == InboxStatus.Completed
                ? source
                : source.AsCompleted());

            if (await TrySaveTrackedEntityAsync(context, entity, cancellationToken).ConfigureAwait(false))
            {
                persistedMessageIds.Add(entity.Id);
            }
        }

        return persistedMessageIds;
    }

    /// <summary>
    ///     Applies failed status and retry metadata for one or more envelopes.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="envelopes">The failed envelopes to persist.</param>
    /// <param name="cancellationToken">A token that cancels the update.</param>
    /// <returns>The message identifiers updated under the lease guard.</returns>
    private async Task<HashSet<Guid>> ApplyFailedAsync(
        IInboxDbContext context,
        IReadOnlyList<InboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        if (context is not DbContext dbContext)
        {
            throw new InvalidOperationException("Terminal persist requires a DbContext-backed inbox database context.");
        }

        if (!EfCoreBulkUpdateCapabilities.SupportsExecuteUpdate(dbContext))
        {
            return await ApplyFailedTrackedAsync(context, envelopes, cancellationToken).ConfigureAwait(false);
        }

        var persistedMessageIds = new HashSet<Guid>();

        foreach (var envelope in envelopes)
        {
            var affected = await dbContext.Set<InboxMessageEntity>()
                .Where(message =>
                    message.Id == envelope.Id &&
                    message.Status == InboxStatus.Processing &&
                    message.LeaseOwner == envelope.LeaseOwner &&
                    message.LeaseGeneration == envelope.LeaseGeneration)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(message => message.Status, InboxStatus.Failed)
                        .SetProperty(message => message.VisibleAfter, envelope.VisibleAfter)
                        .SetProperty(message => message.AttemptCount, envelope.AttemptCount)
                        .SetProperty(message => message.LeaseOwner, (string?) null)
                        .SetProperty(message => message.LeaseExpiresAt, (DateTimeOffset?) null)
                        .SetProperty(message => message.LastLeaseOwner, envelope.LeaseOwner)
                        .SetProperty(message => message.LastError, envelope.LastError)
                        .SetProperty(message => message.ErrorType, envelope.ErrorType)
                        .SetProperty(message => message.FirstFailedAt, message => message.FirstFailedAt ?? envelope.FirstFailedAt),
                    cancellationToken)
                .ConfigureAwait(false);

            if (affected > 0)
            {
                persistedMessageIds.Add(envelope.Id);
            }
        }

        return persistedMessageIds;
    }

    /// <summary>
    ///     Applies failed status using tracked entities for providers without bulk update support.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="envelopes">The failed envelopes to persist.</param>
    /// <param name="cancellationToken">A token that cancels the update.</param>
    /// <returns>The message identifiers updated under the lease guard.</returns>
    /// <remarks>
    ///     Each row saves separately so a re-lease committed after the tracked load skips only that row through the
    ///     lease-generation concurrency token instead of failing the whole batch.
    /// </remarks>
    private async Task<HashSet<Guid>> ApplyFailedTrackedAsync(
        IInboxDbContext context,
        IReadOnlyList<InboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        var envelopeById = envelopes.ToDictionary(envelope => envelope.Id);

        var entities = await context.InboxMessages
            .Where(message => envelopeById.Keys.Contains(message.Id))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var persistedMessageIds = new HashSet<Guid>();

        foreach (var entity in entities)
        {
            var source = envelopeById[entity.Id];

            if (!CanApplyInFlightTerminalState(entity, source))
            {
                continue;
            }

            ApplyMutableState(entity, source);

            if (await TrySaveTrackedEntityAsync(context, entity, cancellationToken).ConfigureAwait(false))
            {
                persistedMessageIds.Add(entity.Id);
            }
        }

        return persistedMessageIds;
    }

    /// <summary>
    ///     Applies dead-letter status for one or more envelopes.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="envelopes">The dead-lettered envelopes to persist.</param>
    /// <param name="cancellationToken">A token that cancels the update.</param>
    /// <returns>The message identifiers updated under the lease guard.</returns>
    private async Task<HashSet<Guid>> ApplyDeadLetteredAsync(
        IInboxDbContext context,
        IReadOnlyList<InboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        if (context is not DbContext dbContext)
        {
            throw new InvalidOperationException("Terminal persist requires a DbContext-backed inbox database context.");
        }

        if (!EfCoreBulkUpdateCapabilities.SupportsExecuteUpdate(dbContext))
        {
            return await ApplyDeadLetteredTrackedAsync(context, envelopes, cancellationToken).ConfigureAwait(false);
        }

        var persistedMessageIds = new HashSet<Guid>();

        foreach (var envelope in envelopes)
        {
            var affected = await dbContext.Set<InboxMessageEntity>()
                .Where(message =>
                    message.Id == envelope.Id &&
                    message.Status == InboxStatus.Processing &&
                    message.LeaseOwner == envelope.LeaseOwner &&
                    message.LeaseGeneration == envelope.LeaseGeneration)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(message => message.Status, InboxStatus.DeadLettered)
                        .SetProperty(message => message.AttemptCount, envelope.AttemptCount)
                        .SetProperty(message => message.LeaseOwner, (string?) null)
                        .SetProperty(message => message.LeaseExpiresAt, (DateTimeOffset?) null)
                        .SetProperty(message => message.LastLeaseOwner, envelope.LeaseOwner)
                        .SetProperty(message => message.LastError, envelope.LastError)
                        .SetProperty(message => message.ErrorType, envelope.ErrorType)
                        .SetProperty(message => message.FirstFailedAt, message => message.FirstFailedAt ?? envelope.FirstFailedAt)
                        .SetProperty(message => message.DeadLetteredAt, envelope.DeadLetteredAt ?? _timeProvider.GetUtcNow()),
                    cancellationToken)
                .ConfigureAwait(false);

            if (affected > 0)
            {
                persistedMessageIds.Add(envelope.Id);
            }
        }

        return persistedMessageIds;
    }

    /// <summary>
    ///     Applies dead-letter status using tracked entities for providers without bulk update support.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="envelopes">The dead-lettered envelopes to persist.</param>
    /// <param name="cancellationToken">A token that cancels the update.</param>
    /// <returns>The message identifiers updated under the lease guard.</returns>
    /// <remarks>
    ///     Each row saves separately so a re-lease committed after the tracked load skips only that row through the
    ///     lease-generation concurrency token instead of failing the whole batch.
    /// </remarks>
    private async Task<HashSet<Guid>> ApplyDeadLetteredTrackedAsync(
        IInboxDbContext context,
        IReadOnlyList<InboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        var envelopeById = envelopes.ToDictionary(envelope => envelope.Id);

        var entities = await context.InboxMessages
            .Where(message => envelopeById.Keys.Contains(message.Id))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var persistedMessageIds = new HashSet<Guid>();

        foreach (var entity in entities)
        {
            var source = envelopeById[entity.Id];

            if (!CanApplyInFlightTerminalState(entity, source))
            {
                continue;
            }

            ApplyMutableState(entity, source);

            if (await TrySaveTrackedEntityAsync(context, entity, cancellationToken).ConfigureAwait(false))
            {
                persistedMessageIds.Add(entity.Id);
            }
        }

        return persistedMessageIds;
    }

    /// <summary>
    ///     Determines whether a terminal persist can be applied to one tracked in-flight row.
    /// </summary>
    /// <param name="entity">The tracked entity loaded from storage.</param>
    /// <param name="envelope">The post-transition envelope supplied by the processor.</param>
    /// <returns><see langword="true" /> when the row is still leased by the same owner; otherwise, <see langword="false" />.</returns>
    private static bool CanApplyInFlightTerminalState(InboxMessageEntity entity, InboxEnvelope envelope)
    {
        return entity.Status == InboxStatus.Processing &&
               string.Equals(entity.LeaseOwner, envelope.LeaseOwner, StringComparison.Ordinal) &&
               entity.LeaseGeneration == envelope.LeaseGeneration;
    }

    /// <summary>
    ///     Saves one tracked terminal update, treating a lost lease race as a skip instead of an overwrite.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="entity">The tracked entity carrying the terminal state.</param>
    /// <param name="cancellationToken">A token that cancels the save.</param>
    /// <returns><see langword="true" /> when the update committed; otherwise, <see langword="false" />.</returns>
    /// <remarks>
    ///     The lease generation is an Entity Framework concurrency token, so a re-lease committed after the tracked
    ///     load fails this save with <see cref="DbUpdateConcurrencyException" /> instead of overwriting the new holder.
    /// </remarks>
    private static async Task<bool> TrySaveTrackedEntityAsync(
        IInboxDbContext context,
        InboxMessageEntity entity,
        CancellationToken cancellationToken)
    {
        try
        {
            await SaveChangesAsync(context, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            DetachConflictedEntity(context, entity);
            return false;
        }
    }

    /// <summary>
    ///     Detaches an entity that lost a lease race so its stale update is not retried by a later save.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="entity">The conflicted entity.</param>
    private static void DetachConflictedEntity(IInboxDbContext context, InboxMessageEntity entity)
    {
        if (context is DbContext dbContext)
        {
            dbContext.Entry(entity).State = EntityState.Detached;
        }
    }

    /// <summary>
    ///     Runs one store operation against a resolved database context.
    /// </summary>
    /// <typeparam name="TResult">The operation result type.</typeparam>
    /// <param name="action">The action that uses the context.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The action result.</returns>
    private async Task<TResult> ExecuteAsync<TResult>(
        Func<IInboxDbContext, CancellationToken, Task<TResult>> action,
        CancellationToken cancellationToken)
    {
        if (_existingContext is not null)
        {
            return await action(_existingContext, cancellationToken).ConfigureAwait(false);
        }

        if (_contextFactory is not null)
        {
            // The caller owns contexts this factory returns: callers commonly hand back one shared context, which
            // disposing here would break on the next operation.
            var context = await _contextFactory(cancellationToken).ConfigureAwait(false);
            return await action(context, cancellationToken).ConfigureAwait(false);
        }

        if (_operationContextFactory is null)
        {
            throw new InvalidOperationException("The inbox store is not configured with a context factory.");
        }

        var operationContext = await _operationContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await action(operationContext, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await DisposeContextAsync(operationContext).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Disposes a database context created for one store operation.
    /// </summary>
    /// <param name="context">The context to dispose.</param>
    /// <returns>A task that completes when disposal finishes.</returns>
    private static async ValueTask DisposeContextAsync(IInboxDbContext context)
    {
        if (context is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            return;
        }

        if (context is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    /// <summary>
    ///     Runs one store operation that does not return a value.
    /// </summary>
    /// <param name="action">The action that uses the context.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that returns <see langword="true" /> after the operation completes.</returns>
    private Task<bool> ExecuteAsync(
        Func<IInboxDbContext, CancellationToken, Task> action,
        CancellationToken cancellationToken)
    {
        return ExecuteAsync(async (context, token) =>
        {
            await action(context, token).ConfigureAwait(false);
            return true;
        }, cancellationToken);
    }

    /// <summary>
    ///     Leases commands using a supported relational provider dialect.
    /// </summary>
    /// <param name="dbContext">The database context.</param>
    /// <param name="provider">The resolved storage provider.</param>
    /// <param name="request">The lease request.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The leased command envelopes.</returns>
    private async Task<IReadOnlyList<InboxEnvelope>> LeasePendingRelationalAsync(
        DbContext dbContext,
        EfCoreStorageProvider provider,
        InboxLeaseRequest request,
        CancellationToken cancellationToken)
    {
        var leaseExpiresAt = request.Now.Add(request.LeaseDuration);
        var staleCutoff = request.Now.Add(-request.LeaseDuration);
        var tenantId = request.TenantId is null
            ? null
            : EfCoreIdempotencyResolution.NormalizeTenantId(request.TenantId);

        var rows = provider switch
        {
            EfCoreStorageProvider.PostgreSql => await EfCoreRelationalLeaseExecutor
                .LeasePostgreSqlAsync<InboxMessageLeaseRow>(
                    dbContext,
                    EfCoreLeaseComponent.Inbox,
                    provider,
                    _options.SchemaName,
                    _options.TableName,
                    (int) InboxStatus.Pending,
                    (int) InboxStatus.Failed,
                    request.Now,
                    (int) InboxStatus.Processing,
                    request.BatchSize,
                    request.LeaseOwner,
                    leaseExpiresAt,
                    tenantId,
                    staleCutoff,
                    cancellationToken)
                .ConfigureAwait(false),
            EfCoreStorageProvider.SqlServer => await EfCoreRelationalLeaseExecutor
                .LeaseSqlServerAsync<InboxMessageLeaseRow>(
                    dbContext,
                    EfCoreLeaseComponent.Inbox,
                    provider,
                    _options.SchemaName,
                    _options.TableName,
                    (int) InboxStatus.Pending,
                    (int) InboxStatus.Failed,
                    request.Now,
                    (int) InboxStatus.Processing,
                    request.BatchSize,
                    request.LeaseOwner,
                    leaseExpiresAt,
                    tenantId,
                    staleCutoff,
                    cancellationToken)
                .ConfigureAwait(false),
            EfCoreStorageProvider.MySql => await EfCoreRelationalLeaseExecutor
                .LeaseMySqlAsync<InboxMessageLeaseRow>(
                    dbContext,
                    EfCoreLeaseComponent.Inbox,
                    provider,
                    _options.SchemaName,
                    _options.TableName,
                    (int) InboxStatus.Pending,
                    (int) InboxStatus.Failed,
                    request.Now,
                    (int) InboxStatus.Processing,
                    request.BatchSize,
                    request.LeaseOwner,
                    leaseExpiresAt,
                    tenantId,
                    staleCutoff,
                    cancellationToken)
                .ConfigureAwait(false),
            _ => throw new NotSupportedException(
                $"Inbox leasing is not supported for Entity Framework provider '{provider}'.")
        };

        return rows.Select(ToEnvelope).ToArray();
    }

    /// <summary>
    ///     Leases commands using in-memory queries guarded by a process lock.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="request">The lease request.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The leased command envelopes.</returns>
    private async Task<IReadOnlyList<InboxEnvelope>> LeasePendingInMemoryAsync(
        IInboxDbContext context,
        InboxLeaseRequest request,
        CancellationToken cancellationToken)
    {
        await InMemoryLeaseLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await LeasePendingInMemoryCoreAsync(context, request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            InMemoryLeaseLock.Release();
        }
    }

    /// <summary>
    ///     Leases commands from the in-memory or SQLite provider inside the in-process lease lock.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="request">The lease request.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The leased command envelopes.</returns>
    private async Task<IReadOnlyList<InboxEnvelope>> LeasePendingInMemoryCoreAsync(
        IInboxDbContext context,
        InboxLeaseRequest request,
        CancellationToken cancellationToken)
    {
        var now = request.Now;
        var leaseExpiresAt = request.Now.Add(request.LeaseDuration);
        var staleCutoff = request.Now.Add(-request.LeaseDuration);
        var pendingStatus = InboxStatus.Pending;
        var failedStatus = InboxStatus.Failed;
        var processingStatus = InboxStatus.Processing;
        var tenantId = request.TenantId is null
            ? null
            : EfCoreIdempotencyResolution.NormalizeTenantId(request.TenantId);

        var candidates = await context.InboxMessages
            .Where(message =>
                (tenantId == null || message.TenantId == tenantId) &&
                ((message.Status == pendingStatus || message.Status == failedStatus) && (message.VisibleAfter == null || message.VisibleAfter <= now) ||
                 message.Status == processingStatus && message.LeaseExpiresAt != null && message.LeaseExpiresAt <= now ||
                 message.Status == processingStatus && message.LeaseExpiresAt == null && message.CreatedAt < staleCutoff))
            .OrderBy(message => message.CreatedAt)
            .Take(request.BatchSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var message in candidates)
        {
            ApplyMutableState(message, ToEnvelope(message).AsLeased(request.LeaseOwner, leaseExpiresAt), now);
        }

        if (context is DbContext dbContext)
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return candidates.Select(ToEnvelope).ToArray();
    }

    /// <summary>
    ///     Leases SQLite rows atomically inside a <c>BEGIN IMMEDIATE</c> transaction with a single
    ///     <c>UPDATE ... RETURNING</c> statement.
    /// </summary>
    /// <param name="dbContext">The SQLite database context.</param>
    /// <param name="context">The LiteBus inbox context.</param>
    /// <param name="request">The lease request.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The rows claimed by this transaction.</returns>
    private async Task<IReadOnlyList<InboxEnvelope>> LeasePendingSqliteAsync(
        DbContext dbContext,
        IInboxDbContext context,
        InboxLeaseRequest request,
        CancellationToken cancellationToken)
    {
        _ = context;

        var leaseExpiresAt = request.Now.Add(request.LeaseDuration);
        var staleCutoff = request.Now.Add(-request.LeaseDuration);
        var tenantId = request.TenantId is null
            ? null
            : EfCoreIdempotencyResolution.NormalizeTenantId(request.TenantId);
        var qualifiedTableName = EfCoreRelationalTableQualifier.Qualify(
            EfCoreStorageProvider.Sqlite,
            _options.SchemaName,
            _options.TableName);
        var sql = EfCoreSqliteLeaseSql.BuildLeasePending(
            EfCoreLeaseComponent.Inbox,
            qualifiedTableName,
            tenantId is not null);

        var usesTicks = dbContext.Model
            .FindEntityType(typeof(InboxMessageEntity))?
            .FindProperty(nameof(InboxMessageEntity.CreatedAt))?
            .GetValueConverter()?
            .ProviderClrType == typeof(long);

        object nowValue = usesTicks ? request.Now.UtcTicks : request.Now;
        object expiresAtValue = usesTicks ? leaseExpiresAt.UtcTicks : leaseExpiresAt;
        object staleCutoffValue = usesTicks ? staleCutoff.UtcTicks : staleCutoff;

        List<object> parameters =
        [
            (int) InboxStatus.Pending,
            (int) InboxStatus.Failed,
            nowValue,
            (int) InboxStatus.Processing,
            request.BatchSize,
            request.LeaseOwner,
            expiresAtValue,
            staleCutoffValue
        ];

        if (tenantId is not null)
        {
            parameters.Add(tenantId);
        }

        var connection = dbContext.Database.GetDbConnection();
        var shouldClose = connection.State == ConnectionState.Closed;

        if (shouldClose)
        {
            await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        var startedTransaction = false;

        try
        {
            if (dbContext.Database.CurrentTransaction is null)
            {
                using var beginCommand = connection.CreateCommand();
                beginCommand.CommandText = "BEGIN IMMEDIATE;";
                await beginCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                startedTransaction = true;
            }

            var entities = await dbContext.Set<InboxMessageEntity>()
                .FromSqlRaw(sql, [.. parameters])
                .AsNoTracking()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (startedTransaction)
            {
                using var commitCommand = connection.CreateCommand();
                commitCommand.CommandText = "COMMIT;";
                await commitCommand.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
                startedTransaction = false;
            }

            return entities
                .OrderBy(entity => entity.CreatedAt)
                .ThenBy(entity => entity.Id)
                .Select(ToEnvelope)
                .ToArray();
        }
        catch
        {
            if (startedTransaction)
            {
                using var rollbackCommand = connection.CreateCommand();
                rollbackCommand.CommandText = "ROLLBACK;";
                await rollbackCommand.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
            }

            throw;
        }
        finally
        {
            if (shouldClose)
            {
                await dbContext.Database.CloseConnectionAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Finds a tracked inbox row matching the message identifier or idempotency key.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="messageId">The message identifier.</param>
    /// <param name="tenantId">The tenant identifier.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <returns>The tracked entity when found; otherwise, <see langword="null" />.</returns>
    private static InboxMessageEntity? FindLocalEntity(
        IInboxDbContext context,
        Guid messageId,
        string? tenantId,
        string? idempotencyKey)
    {
        var normalizedTenantId = EfCoreIdempotencyResolution.NormalizeTenantId(tenantId);

        return context.InboxMessages.Local.FirstOrDefault(message =>
            message.Id == messageId ||
            !string.IsNullOrWhiteSpace(idempotencyKey) &&
            message.IdempotencyKey == idempotencyKey &&
            EfCoreIdempotencyResolution.NormalizeTenantId(message.TenantId) == normalizedTenantId);
    }

    /// <summary>
    ///     Records one batch result so later duplicate identifiers resolve to the same envelope.
    /// </summary>
    /// <param name="seenIds">The message identifiers already resolved in the batch.</param>
    /// <param name="seenIdempotencyScopes">The tenant-scoped idempotency keys already resolved in the batch.</param>
    /// <param name="envelope">The source envelope from the batch request.</param>
    /// <param name="result">The resolved envelope returned for the batch slot.</param>
    private static void RememberBatchResult(
        Dictionary<Guid, InboxEnvelope> seenIds,
        Dictionary<string, InboxEnvelope> seenIdempotencyScopes,
        InboxEnvelope envelope,
        InboxEnvelope result)
    {
        EfCoreIdempotencyResolution.RememberBatchResult(
            seenIds,
            seenIdempotencyScopes,
            envelope,
            result,
            envelope => envelope.Id,
            envelope => envelope.TenantId,
            envelope => envelope.IdempotencyKey);
    }

    /// <summary>
    ///     Finds an existing row after a duplicate insert attempt.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="messageId">The message identifier from the attempted insert.</param>
    /// <param name="tenantId">The tenant identifier from the attempted insert.</param>
    /// <param name="idempotencyKey">The idempotency key from the attempted insert.</param>
    /// <param name="cancellationToken">A token that cancels the lookup.</param>
    /// <returns>The existing entity when found; otherwise, <see langword="null" />.</returns>
    private static async Task<InboxMessageEntity?> FindExistingEntityAsync(
        IInboxDbContext context,
        Guid messageId,
        string? tenantId,
        string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return await context.InboxMessages
                .AsNoTracking()
                .SingleOrDefaultAsync(message => message.Id == messageId, cancellationToken)
                .ConfigureAwait(false);
        }

        var normalizedTenantId = EfCoreIdempotencyResolution.NormalizeTenantId(tenantId);

        return await context.InboxMessages
            .AsNoTracking()
            .Where(message =>
                message.Id == messageId ||
                message.IdempotencyKey == idempotencyKey &&
                message.TenantId == normalizedTenantId)
            .OrderBy(message => message.Id == messageId ? 0 : 1)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Persists pending changes through the underlying <see cref="DbContext" />.
    /// </summary>
    /// <param name="context">The inbox database context.</param>
    /// <param name="cancellationToken">A token that cancels the save operation.</param>
    /// <returns>The number of state entries written to the database.</returns>
    private static Task<int> SaveChangesAsync(IInboxDbContext context, CancellationToken cancellationToken)
    {
        if (context is not DbContext dbContext)
        {
            throw new InvalidOperationException("The inbox database context must inherit from DbContext.");
        }

        return dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    ///     Reloads a tracked entity from the database so provider-specific JSON columns return canonical values.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="entity">The entity to reload.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the entity has been reloaded.</returns>
    private static async Task ReloadEntityAsync(
        IInboxDbContext context,
        InboxMessageEntity entity,
        CancellationToken cancellationToken)
    {
        if (context is DbContext dbContext)
        {
            await dbContext.Entry(entity).ReloadAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Detaches a failed insert entity so the context can continue tracking other rows.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="entity">The entity that failed to insert.</param>
    private static void DetachFailedInsert(IInboxDbContext context, InboxMessageEntity entity)
    {
        if (context is DbContext dbContext)
        {
            dbContext.Entry(entity).State = EntityState.Detached;
        }
    }

    /// <summary>
    ///     Re-inserts batch envelopes that were rolled back with a failed batch insert.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="missing">The batch positions whose envelopes were not found after the failed insert.</param>
    /// <param name="results">The batch results receiving one outcome per missing envelope.</param>
    /// <param name="seenIds">The message identifiers already resolved in the batch.</param>
    /// <param name="seenIdempotencyScopes">The tenant-scoped idempotency keys already resolved in the batch.</param>
    /// <param name="cancellationToken">A token that cancels the re-insert.</param>
    /// <returns>A task that completes when every missing envelope has a batch result.</returns>
    /// <remarks>
    ///     A failed <c>SaveChanges</c> rolls back every row of the batch, so envelopes that are still missing are
    ///     genuinely new and must be inserted again rather than reported as already accepted. When the re-insert also
    ///     fails, each missing envelope is resolved once more: rows a concurrent writer committed in the meantime
    ///     resolve as already accepted, and only envelopes that are still missing throw, with the re-insert failure
    ///     chained so the database error is never masked.
    /// </remarks>
    private static async Task ReinsertMissingAsync(
        IInboxDbContext context,
        List<(int Index, InboxEnvelope Envelope)> missing,
        InboxAppendResult[] results,
        Dictionary<Guid, InboxEnvelope> seenIds,
        Dictionary<string, InboxEnvelope> seenIdempotencyScopes,
        CancellationToken cancellationToken)
    {
        var retryEntities = missing.Select(entry => ToEntity(entry.Envelope)).ToList();
        context.InboxMessages.AddRange(retryEntities);

        try
        {
            await SaveChangesAsync(context, cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException retryException)
        {
            foreach (var entity in retryEntities)
            {
                DetachFailedInsert(context, entity);
            }

            var stillMissing = new List<Guid>(missing.Count);

            foreach (var (index, envelope) in missing)
            {
                var stored = await FindExistingEntityAsync(
                        context,
                        envelope.Id,
                        envelope.TenantId,
                        envelope.IdempotencyKey,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (stored is null)
                {
                    stillMissing.Add(envelope.Id);
                    continue;
                }

                ThrowIfCrossTenantMessageIdMatch(envelope, stored);
                results[index] = new InboxAppendResult(ToEnvelope(stored), InboxAcceptOutcome.AlreadyAccepted);
                RememberBatchResult(seenIds, seenIdempotencyScopes, envelope, results[index].Envelope);
            }

            if (stillMissing.Count > 0)
            {
                throw new InvalidOperationException(
                    "The inbox batch insert failed and the missing messages could not be inserted.",
                    retryException);
            }

            return;
        }

        for (var retryIndex = 0; retryIndex < missing.Count; retryIndex++)
        {
            await ReloadEntityAsync(context, retryEntities[retryIndex], cancellationToken).ConfigureAwait(false);
            var stored = ToEnvelope(retryEntities[retryIndex]);
            results[missing[retryIndex].Index] = new InboxAppendResult(stored, InboxAcceptOutcome.Accepted);
            RememberBatchResult(seenIds, seenIdempotencyScopes, missing[retryIndex].Envelope, stored);
        }
    }

    /// <summary>
    ///     Detaches a failed insert entity so the context can continue tracking other rows.
    /// </summary>
    /// <param name="entity">The entity to map.</param>
    /// <returns>The mapped envelope.</returns>
    private static InboxEnvelope ToEnvelope(InboxMessageEntity entity)
    {
        return new InboxEnvelope
        {
            Id = entity.Id,
            ContractName = entity.ContractName,
            ContractVersion = entity.ContractVersion,
            Payload = entity.Payload,
            CreatedAt = entity.CreatedAt,
            VisibleAfter = entity.VisibleAfter,
            AttemptCount = entity.AttemptCount,
            Status = entity.Status,
            IdempotencyKey = entity.IdempotencyKey,
            LeaseOwner = entity.LeaseOwner,
            LeaseGeneration = entity.LeaseGeneration,
            LeaseExpiresAt = entity.LeaseExpiresAt,
            LastError = entity.LastError,
            CorrelationId = entity.CorrelationId,
            CausationId = entity.CausationId,
            TenantId = entity.TenantId,
            TraceContext = EfCoreJsonTextNormalizer.Normalize(entity.TraceContext),
            CompletedAt = entity.CompletedAt,
            LastAttemptedAt = entity.LastAttemptedAt,
            FirstFailedAt = entity.FirstFailedAt,
            DeadLetteredAt = entity.DeadLetteredAt,
            LastLeaseOwner = entity.LastLeaseOwner,
            ErrorType = entity.ErrorType
        };
    }

    /// <summary>
    ///     Maps a lease SQL row to an inbox envelope.
    /// </summary>
    /// <param name="row">The row returned by PostgreSQL lease SQL.</param>
    /// <returns>The mapped envelope.</returns>
    private static InboxEnvelope ToEnvelope(InboxMessageLeaseRow row)
    {
        return new InboxEnvelope
        {
            Id = row.Id,
            ContractName = row.ContractName,
            ContractVersion = row.ContractVersion,
            Payload = row.Payload,
            CreatedAt = row.CreatedAt,
            VisibleAfter = row.VisibleAfter,
            AttemptCount = row.AttemptCount,
            Status = (InboxStatus) row.Status,
            IdempotencyKey = row.IdempotencyKey,
            LeaseOwner = row.LeaseOwner,
            LeaseGeneration = row.LeaseGeneration,
            LeaseExpiresAt = row.LeaseExpiresAt,
            LastError = row.LastError,
            CorrelationId = row.CorrelationId,
            CausationId = row.CausationId,
            TenantId = row.TenantId,
            TraceContext = EfCoreJsonTextNormalizer.Normalize(row.TraceContext),
            LastAttemptedAt = row.LastAttemptedAt,
            FirstFailedAt = row.FirstFailedAt,
            DeadLetteredAt = row.DeadLetteredAt,
            LastLeaseOwner = row.LastLeaseOwner,
            ErrorType = row.ErrorType
        };
    }

    /// <summary>
    ///     Maps an inbox envelope to a persistence entity for insert.
    /// </summary>
    /// <param name="envelope">The envelope to map.</param>
    /// <returns>The mapped entity.</returns>
    private static InboxMessageEntity ToEntity(InboxEnvelope envelope)
    {
        return new InboxMessageEntity
        {
            Id = envelope.Id,
            ContractName = envelope.ContractName,
            ContractVersion = envelope.ContractVersion,
            Payload = envelope.Payload,
            CreatedAt = envelope.CreatedAt,
            VisibleAfter = envelope.VisibleAfter,
            AttemptCount = envelope.AttemptCount,
            Status = envelope.Status,
            IdempotencyKey = envelope.IdempotencyKey,
            LeaseOwner = envelope.LeaseOwner,
            LeaseGeneration = envelope.LeaseGeneration,
            LeaseExpiresAt = envelope.LeaseExpiresAt,
            LastError = envelope.LastError,
            CorrelationId = envelope.CorrelationId,
            CausationId = envelope.CausationId,
            TenantId = EfCoreIdempotencyResolution.NormalizeTenantId(envelope.TenantId),
            TraceContext = envelope.TraceContext
        };
    }

    /// <summary>
    ///     Copies lease, status, and error fields from an envelope transition onto a tracked entity.
    /// </summary>
    /// <param name="entity">The entity to update.</param>
    /// <param name="envelope">The envelope produced by a transition method.</param>
    /// <param name="leasedAt">The lease timestamp recorded as <c>last_attempted_at</c> when supplied.</param>
    private void ApplyMutableState(
        InboxMessageEntity entity,
        InboxEnvelope envelope,
        DateTimeOffset? leasedAt = null)
    {
        entity.Status = envelope.Status;
        entity.VisibleAfter = envelope.VisibleAfter;
        entity.AttemptCount = envelope.AttemptCount;
        entity.LeaseGeneration = envelope.LeaseGeneration;

        entity.LeaseOwner = envelope.Status is InboxStatus.Completed or InboxStatus.Failed or InboxStatus.DeadLettered
            ? null
            : envelope.LeaseOwner;

        entity.LeaseExpiresAt = envelope.Status is InboxStatus.Completed or InboxStatus.Failed or InboxStatus.DeadLettered
            ? null
            : envelope.LeaseExpiresAt;

        entity.LastError = envelope.LastError;
        entity.ErrorType = envelope.ErrorType;

        // The lease owner is cleared on every terminal status, so it is copied aside first. Without it the one
        // question a dead-letter listing always asks, which instance was handling this, has no answer.
        if (envelope.LastLeaseOwner is not null)
        {
            entity.LastLeaseOwner = envelope.LastLeaseOwner;
        }

        // Only ever set once, so it keeps naming the first failure rather than the most recent one.
        entity.FirstFailedAt = envelope.FirstFailedAt is null
            ? null
            : entity.FirstFailedAt ?? envelope.FirstFailedAt;

        entity.DeadLetteredAt = envelope.Status == InboxStatus.DeadLettered
            ? envelope.DeadLetteredAt ?? _timeProvider.GetUtcNow()
            : envelope.DeadLetteredAt;

        if (envelope.Status == InboxStatus.Processing && leasedAt is not null)
        {
            entity.LastAttemptedAt = leasedAt;
        }

        if (envelope.Status == InboxStatus.Completed)
        {
            entity.CompletedAt = envelope.CompletedAt ?? _timeProvider.GetUtcNow();
        }
    }

    /// <summary>
    ///     Applies optional inbox message filters to an Entity Framework query.
    /// </summary>
    /// <param name="query">The inbox messages to filter.</param>
    /// <param name="filter">The optional predicates applied to stored rows.</param>
    /// <param name="singleCollectionParameter">
    ///     Whether the message-id list is sent as one collection parameter, as <see cref="EfCoreCollectionParameters" /> decides.
    /// </param>
    /// <returns>The filtered query.</returns>
    private static IQueryable<InboxMessageEntity> ApplyFilter(
        IQueryable<InboxMessageEntity> query,
        InboxMessageFilter filter,
        bool singleCollectionParameter)
    {
        if (filter.MessageId is not null)
        {
            query = query.Where(message => message.Id == filter.MessageId);
        }

        if (filter.MessageIds is { Count: > 0 })
        {
            var messageIds = filter.MessageIds;
            query = singleCollectionParameter
                ? query.Where(message => EF.Parameter(messageIds).Contains(message.Id))
                : query.Where(message => messageIds.Contains(message.Id));
        }

        var statusValues = MaterializeStatusFilter(filter.Statuses);

        if (statusValues is not null)
        {
            query = query.Where(message => statusValues.Contains((int) message.Status));
        }

        if (!string.IsNullOrWhiteSpace(filter.ContractName))
        {
            query = query.Where(message => message.ContractName == filter.ContractName);
        }

        if (!string.IsNullOrWhiteSpace(filter.CorrelationId))
        {
            query = query.Where(message => message.CorrelationId == filter.CorrelationId);
        }

        if (!string.IsNullOrWhiteSpace(filter.CausationId))
        {
            query = query.Where(message => message.CausationId == filter.CausationId);
        }

        if (filter.TenantId is not null)
        {
            var tenantId = EfCoreIdempotencyResolution.NormalizeTenantId(filter.TenantId);
            query = query.Where(message => message.TenantId == tenantId);
        }

        if (filter.CreatedAfter is not null)
        {
            query = query.Where(message => message.CreatedAt >= filter.CreatedAfter);
        }

        if (filter.CreatedBefore is not null)
        {
            query = query.Where(message => message.CreatedAt <= filter.CreatedBefore);
        }

        return query;
    }

    /// <summary>
    ///     Applies keyset pagination to an Entity Framework query.
    /// </summary>
    /// <param name="query">The inbox messages to page.</param>
    /// <param name="cursor">The opaque cursor from a previous page.</param>
    /// <returns>The query positioned after the supplied cursor.</returns>
    private static IQueryable<InboxMessageEntity> ApplyCursor(
        IQueryable<InboxMessageEntity> query,
        string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return query;
        }

        if (!InboxMessagePageCursor.TryDecode(cursor, out var cursorCreatedAt, out var cursorMessageId))
        {
            throw new ArgumentException("The cursor is invalid.", nameof(cursor));
        }

        return query.Where(message =>
            message.CreatedAt > cursorCreatedAt ||
            message.CreatedAt == cursorCreatedAt && message.Id > cursorMessageId);
    }

    /// <summary>
    ///     Builds a page result from one over-fetched query batch.
    /// </summary>
    /// <param name="envelopes">The ordered envelopes including one optional lookahead row.</param>
    /// <param name="pageSize">The requested page size.</param>
    /// <returns>The page returned to callers.</returns>
    private static InboxMessagePage BuildPage(List<InboxEnvelope> envelopes, int pageSize)
    {
        var hasMore = envelopes.Count > pageSize;
        var items = hasMore ? envelopes.Take(pageSize).ToList() : envelopes;

        var nextCursor = hasMore
            ? InboxMessagePageCursor.Encode(items[^1].CreatedAt, items[^1].Id)
            : null;

        return new InboxMessagePage(items, hasMore, nextCursor);
    }

    /// <summary>
    ///     Validates that the requested page size is within the supported range.
    /// </summary>
    /// <param name="pageSize">The requested page size.</param>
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

    /// <summary>
    ///     Copies status filters into a primitive array that Entity Framework can translate.
    /// </summary>
    /// <param name="statuses">The optional status filter values.</param>
    /// <returns>The copied status values, or <see langword="null" /> when status is not filtered.</returns>
    private static int[]? MaterializeStatusFilter(IReadOnlyList<InboxStatus>? statuses)
    {
        if (statuses is not { Count: > 0 })
        {
            return null;
        }

        var values = new int[statuses.Count];

        for (var index = 0; index < statuses.Count; index++)
        {
            values[index] = (int) statuses[index];
        }

        return values;
    }

    /// <summary>
    ///     Represents one row returned by relational lease SQL.
    /// </summary>
    private sealed class InboxMessageLeaseRow
    {
        /// <summary>
        ///     Gets or sets the message identifier column.
        /// </summary>
        [Column("message_id")]
        public Guid Id { get; set; }

        /// <summary>
        ///     Gets or sets the contract name column.
        /// </summary>
        [Column("contract_name")]
        public string ContractName { get; set; } = string.Empty;

        /// <summary>
        ///     Gets or sets the contract version column.
        /// </summary>
        [Column("contract_version")]
        public int ContractVersion { get; set; }

        /// <summary>
        ///     Gets or sets the payload column.
        /// </summary>
        [Column("payload")]
        public string Payload { get; set; } = string.Empty;

        /// <summary>
        ///     Gets or sets the created timestamp column.
        /// </summary>
        [Column("created_at")]
        public DateTimeOffset CreatedAt { get; set; }

        /// <summary>
        ///     Gets or sets the visible-after column.
        /// </summary>
        [Column("visible_after")]
        public DateTimeOffset? VisibleAfter { get; set; }

        /// <summary>
        ///     Gets or sets the attempt count column.
        /// </summary>
        [Column("attempt_count")]
        public int AttemptCount { get; set; }

        /// <summary>
        ///     Gets or sets the status column stored as an integer.
        /// </summary>
        [Column("status")]
        public int Status { get; set; }

        /// <summary>
        ///     Gets or sets the idempotency key column.
        /// </summary>
        [Column("idempotency_key")]
        public string? IdempotencyKey { get; set; }

        /// <summary>
        ///     Gets or sets the lease owner column.
        /// </summary>
        [Column("lease_owner")]
        public string? LeaseOwner { get; set; }

        /// <summary>
        ///     Gets or sets the lease fencing generation column.
        /// </summary>
        [Column("lease_generation")]
        public long LeaseGeneration { get; set; }

        /// <summary>
        ///     Gets or sets the lease expiration column.
        /// </summary>
        [Column("lease_expires_at")]
        public DateTimeOffset? LeaseExpiresAt { get; set; }

        /// <summary>
        ///     Gets or sets the last error column.
        /// </summary>
        [Column("last_error")]
        public string? LastError { get; set; }

        /// <summary>
        ///     Gets or sets the correlation identifier column.
        /// </summary>
        [Column("correlation_id")]
        public string? CorrelationId { get; set; }

        /// <summary>
        ///     Gets or sets the causation identifier column.
        /// </summary>
        [Column("causation_id")]
        public string? CausationId { get; set; }

        /// <summary>
        ///     Gets or sets the tenant identifier column.
        /// </summary>
        [Column("tenant_id")]
        public string? TenantId { get; set; }

        /// <summary>
        ///     Gets or sets the trace context column stored as JSON text.
        /// </summary>
        [Column("trace_context")]
        public string? TraceContext { get; set; }

        /// <summary>
        ///     Gets or sets the last attempt timestamp column.
        /// </summary>
        [Column("last_attempted_at")]
        public DateTimeOffset? LastAttemptedAt { get; set; }

        /// <summary>
        ///     Gets or sets the first failure timestamp column.
        /// </summary>
        [Column("first_failed_at")]
        public DateTimeOffset? FirstFailedAt { get; set; }

        /// <summary>
        ///     Gets or sets the dead-letter timestamp column.
        /// </summary>
        [Column("dead_lettered_at")]
        public DateTimeOffset? DeadLetteredAt { get; set; }

        /// <summary>
        ///     Gets or sets the most recent lease owner column.
        /// </summary>
        [Column("last_lease_owner")]
        public string? LastLeaseOwner { get; set; }

        /// <summary>
        ///     Gets or sets the failure type column.
        /// </summary>
        [Column("error_type")]
        public string? ErrorType { get; set; }
    }

    /// <summary>
    ///     Throws when a message identifier already exists for another tenant.
    /// </summary>
    /// <param name="envelope">The envelope attempted for insert.</param>
    /// <param name="existing">The conflicting entity already stored or tracked by the context.</param>
    /// <exception cref="IdempotencyConflictException">
    ///     The stored row shares the message id but belongs to a different tenant.
    /// </exception>
    /// <remarks>
    ///     The message identifier lookup is global while the idempotency-key lookup is tenant-scoped, so only an
    ///     identifier match can span tenants. Returning the foreign row would expose its metadata and silently drop
    ///     the second tenant's message, so a cross-tenant identifier hit is always a conflict, regardless of the
    ///     configured conflict mode.
    /// </remarks>
    private static void ThrowIfCrossTenantMessageIdMatch(InboxEnvelope envelope, InboxMessageEntity existing)
    {
        if (existing.Id == envelope.Id &&
            !string.Equals(
                EfCoreIdempotencyResolution.NormalizeTenantId(envelope.TenantId),
                EfCoreIdempotencyResolution.NormalizeTenantId(existing.TenantId),
                StringComparison.Ordinal))
        {
            throw new IdempotencyConflictException(
                $"An inbox message with message id '{envelope.Id}' already exists for another tenant.");
        }
    }

    /// <summary>
    ///     Throws when a batch message identifier already exists for another tenant.
    /// </summary>
    /// <param name="envelope">The envelope attempted for insert.</param>
    /// <param name="existing">The envelope already resolved in the batch.</param>
    /// <exception cref="IdempotencyConflictException">
    ///     The resolved envelope shares the message id but belongs to a different tenant.
    /// </exception>
    private static void ThrowIfCrossTenantMessageIdMatch(InboxEnvelope envelope, InboxEnvelope existing)
    {
        if (existing.Id == envelope.Id &&
            !string.Equals(
                EfCoreIdempotencyResolution.NormalizeTenantId(envelope.TenantId),
                EfCoreIdempotencyResolution.NormalizeTenantId(existing.TenantId),
                StringComparison.Ordinal))
        {
            throw new IdempotencyConflictException(
                $"An inbox message with message id '{envelope.Id}' already exists for another tenant.");
        }
    }

    /// <summary>
    ///     Throws when a duplicate idempotency key or message identifier is rejected under strict conflict mode.
    /// </summary>
    /// <param name="envelope">The envelope attempted for insert.</param>
    /// <param name="existing">The conflicting entity already stored or tracked by the context.</param>
    private static void ThrowIfStrictConflict(InboxEnvelope envelope, InboxMessageEntity existing)
    {
        if (envelope.IdempotencyConflictMode != IdempotencyConflictMode.Strict)
        {
            return;
        }

        if (envelope.Id == existing.Id &&
            string.Equals(envelope.ContractName, existing.ContractName, StringComparison.Ordinal) &&
            envelope.ContractVersion == existing.ContractVersion &&
            string.Equals(envelope.Payload, existing.Payload, StringComparison.Ordinal) &&
            string.Equals(envelope.IdempotencyKey, existing.IdempotencyKey, StringComparison.Ordinal) &&
            string.Equals(envelope.CorrelationId, existing.CorrelationId, StringComparison.Ordinal) &&
            string.Equals(envelope.CausationId, existing.CausationId, StringComparison.Ordinal) &&
            string.Equals(
                EfCoreIdempotencyResolution.NormalizeTenantId(envelope.TenantId),
                EfCoreIdempotencyResolution.NormalizeTenantId(existing.TenantId),
                StringComparison.Ordinal))
        {
            return;
        }

        throw new IdempotencyConflictException(
            $"An inbox message with idempotency key '{envelope.IdempotencyKey}' or message id '{envelope.Id}' already exists.");
    }

    /// <summary>
    ///     Throws when a batch duplicate is rejected under strict conflict mode.
    /// </summary>
    /// <param name="envelope">The envelope attempted for insert.</param>
    /// <param name="existing">The envelope already resolved in the batch.</param>
    private static void ThrowIfStrictConflict(InboxEnvelope envelope, InboxEnvelope existing)
    {
        if (envelope.IdempotencyConflictMode == IdempotencyConflictMode.Strict &&
            (envelope.Id != existing.Id ||
             !string.Equals(envelope.ContractName, existing.ContractName, StringComparison.Ordinal) ||
             envelope.ContractVersion != existing.ContractVersion ||
             !string.Equals(envelope.Payload, existing.Payload, StringComparison.Ordinal) ||
             !string.Equals(envelope.IdempotencyKey, existing.IdempotencyKey, StringComparison.Ordinal) ||
             !string.Equals(envelope.CorrelationId, existing.CorrelationId, StringComparison.Ordinal) ||
             !string.Equals(envelope.CausationId, existing.CausationId, StringComparison.Ordinal) ||
             !string.Equals(
                 EfCoreIdempotencyResolution.NormalizeTenantId(envelope.TenantId),
                 EfCoreIdempotencyResolution.NormalizeTenantId(existing.TenantId),
                 StringComparison.Ordinal)))
        {
            throw new IdempotencyConflictException(
                $"An inbox message with idempotency key '{envelope.IdempotencyKey}' or message id '{envelope.Id}' already exists.");
        }
    }
}
