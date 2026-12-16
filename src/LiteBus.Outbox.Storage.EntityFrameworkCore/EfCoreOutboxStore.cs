using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Outbox.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore.Leasing;
using LiteBus.Storage.EntityFrameworkCore.Stores;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Outbox.Storage.EntityFrameworkCore;

/// <summary>
///     Entity Framework Core outbox store that implements writer, lease, and state roles.
/// </summary>
/// <remarks>
///     <para>
///         Relational providers use provider-specific skip-locked lease SQL for PostgreSQL, SQL Server, and MySQL.
///         The in-memory and SQLite providers use a process-wide lock with translatable queries and the same
///         visibility rules so unit tests and local SQLite deployments can run without skip-locked SQL.
///     </para>
///     <para>
///         Applications own the <see cref="DbContext" /> and migrations. Call
///         <see cref="OutboxEntityFrameworkCoreModelExtensions.GetModelBuilderConfiguration" /> from
///         <c>OnModelCreating</c> to align schema with this store.
///     </para>
///     <para>
///         The default <see cref="IOutboxStore" /> registration creates a <see cref="DbContext" /> per store call through
///         <see cref="IDbContextFactory{TContext}" /> and commits outbox rows immediately inside
///         <see cref="AddAsync(OutboxEnvelope, CancellationToken)" />. To
///         participate in the caller's unit of work, call
///         <see cref="UseExistingDbContext{TContext}(TContext)" /> or stage envelopes with
///         <see cref="LiteBusOutboxSaveChangesInterceptor" /> before <c>SaveChanges</c>.
///     </para>
/// </remarks>
public sealed class EfCoreOutboxStore :
    IOutboxProcessingStore,
    IOutboxOperationsStore,
    IOutboxTargetedLeaseStore,
    ITransactionalOutboxStore,
    IAsyncDisposable
{
    /// <summary>
    ///     Resolves a database context for direct factory construction used in tests.
    /// </summary>
    private readonly Func<CancellationToken, Task<IOutboxDbContext>>? _contextFactory;

    /// <summary>
    ///     Creates and owns database contexts for store operations registered through the EF Core adapter.
    /// </summary>
    private readonly IEfCoreOutboxDbContextFactory? _operationContextFactory;

    /// <summary>
    ///     The existing database context used when callers need to participate in an outer transaction.
    /// </summary>
    private readonly IOutboxDbContext? _existingContext;

    /// <summary>
    ///     Serializes in-memory outbox leasing across all store instances in the current process.
    /// </summary>
    private static readonly SemaphoreSlim InMemoryLeaseLock = new(1, 1);

    /// <summary>
    ///     Store options that define schema and table names for raw SQL leasing.
    /// </summary>
    private readonly EntityFrameworkCoreOutboxStoreOptions _options;

    /// <summary>
    ///     Gets a value indicating whether add operations call
    ///     <see cref="DbContext.SaveChangesAsync(System.Threading.CancellationToken)" /> immediately.
    /// </summary>
    private readonly bool _saveChangesOnAdd = true;

    /// <summary>
    ///     The clock used for lease timestamps when an explicit <see cref="TimeProvider" /> was supplied by the caller.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Whether an explicit <see cref="TimeProvider" /> was supplied by the caller instead of reading the database clock.
    /// </summary>
    private readonly bool _useExplicitClock;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreOutboxStore" /> class using an EF Core context factory.
    /// </summary>
    /// <param name="operationContextFactory">The factory that creates one database context per store operation.</param>
    /// <param name="options">The store options.</param>
    /// <param name="timeProvider">
    ///     Optional clock for lease timestamps in deterministic tests; when <see langword="null" /> or
    ///     <see cref="TimeProvider.System" />, relational providers read the authoritative database clock.
    /// </param>
    internal EfCoreOutboxStore(
        IEfCoreOutboxDbContextFactory operationContextFactory,
        EntityFrameworkCoreOutboxStoreOptions options,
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
    ///     Initializes a new instance of the <see cref="EfCoreOutboxStore" /> class using a custom context factory.
    /// </summary>
    /// <param name="contextFactory">
    ///     A factory that returns the context for one store operation. The store does not dispose the returned context:
    ///     the caller owns it, whether the factory returns one shared context or a new one per call. A factory that
    ///     creates a new context per call must track and dispose those contexts itself; the storage module registration
    ///     avoids this by creating and disposing one context per operation through <c>IDbContextFactory</c>.
    /// </param>
    /// <param name="options">The store options.</param>
    /// <param name="timeProvider">
    ///     Optional clock for lease timestamps in deterministic tests; when <see langword="null" /> or
    ///     <see cref="TimeProvider.System" />, relational providers read the authoritative database clock.
    /// </param>
    public EfCoreOutboxStore(
        Func<CancellationToken, Task<IOutboxDbContext>> contextFactory,
        EntityFrameworkCoreOutboxStoreOptions options,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);
        ArgumentNullException.ThrowIfNull(options);
        _contextFactory = contextFactory;
        _options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _useExplicitClock = timeProvider is not null && !ReferenceEquals(timeProvider, TimeProvider.System);
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreOutboxStore" /> class bound to an existing context.
    /// </summary>
    /// <param name="context">The existing outbox database context.</param>
    /// <param name="options">The store options.</param>
    /// <param name="saveChangesOnAdd">
    ///     <see langword="true" /> to call <see cref="DbContext.SaveChangesAsync(System.Threading.CancellationToken)" />
    ///     inside
    ///     <see cref="AddAsync(OutboxEnvelope, CancellationToken)" />; otherwise, <see langword="false" />.
    /// </param>
    /// <param name="timeProvider">Optional explicit clock carried over from the store that created this instance.</param>
    private EfCoreOutboxStore(
        IOutboxDbContext context,
        EntityFrameworkCoreOutboxStoreOptions options,
        bool saveChangesOnAdd,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);
        _existingContext = context;
        _options = options;
        _saveChangesOnAdd = saveChangesOnAdd;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _useExplicitClock = timeProvider is not null && !ReferenceEquals(timeProvider, TimeProvider.System);
    }

    /// <summary>
    ///     Gets the timestamp recorded when a terminal envelope carries no published or dead-lettered instant of its own.
    /// </summary>
    private DateTimeOffset TerminalFallbackNow => _useExplicitClock ? _timeProvider.GetUtcNow() : DateTimeOffset.UtcNow;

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

            var deadLettered = context.OutboxMessages.Where(message => message.Status == OutboxStatus.DeadLettered);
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
    public Task<int> DeletePublishedOlderThanAsync(DateTimeOffset olderThan, CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(async (context, token) =>
        {
            if (context is not DbContext dbContext)
            {
                throw new InvalidOperationException("Retention cleanup requires a DbContext-backed outbox database context.");
            }

            var query = dbContext.Set<OutboxMessageEntity>()
                .Where(message => message.Status == OutboxStatus.Published &&
                                  (message.PublishedAt ?? message.CreatedAt) < olderThan);

            return await EfCoreDurableStoreOperations.DeleteMatchingAsync(dbContext, query, token)
                .ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<OutboxStatus, int>> GetStatusCountsAsync(CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(async (context, token) =>
        {
            var counts = await context.OutboxMessages
                .GroupBy(message => message.Status)
                .Select(group => new { Status = group.Key, Count = group.Count() })
                .ToListAsync(token)
                .ConfigureAwait(false);

            return (IReadOnlyDictionary<OutboxStatus, int>) counts.ToDictionary(entry => entry.Status, entry => entry.Count);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<OutboxFailureSummary>> GetFailureSummaryAsync(CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(async (context, token) =>
        {
            var countRows = await context.OutboxMessages
                .Where(message => message.Status == OutboxStatus.Failed || message.Status == OutboxStatus.DeadLettered)
                .GroupBy(message => new { message.ContractName, message.ContractVersion, message.Status })
                .Select(group => new
                {
                    group.Key.ContractName,
                    group.Key.ContractVersion,
                    Status = group.Key.Status,
                    Count = group.Count()
                })
                .ToListAsync(token)
                .ConfigureAwait(false);

            if (countRows.Count == 0)
            {
                return (IReadOnlyList<OutboxFailureSummary>) [];
            }

            var summaries = new List<OutboxFailureSummary>();

            // One indexed top-1 read per failing contract keeps the cost bounded by the number of contracts rather
            // than the number of failing messages, which is the quantity that grows when a probe matters most.
            foreach (var group in countRows.GroupBy(row => new { row.ContractName, row.ContractVersion }))
            {
                var latest = await context.OutboxMessages
                    .Where(message =>
                        (message.Status == OutboxStatus.Failed || message.Status == OutboxStatus.DeadLettered) &&
                        message.ContractName == group.Key.ContractName &&
                        message.ContractVersion == group.Key.ContractVersion)
                    .OrderBy(message => message.LastAttemptedAt == null)
                    .ThenByDescending(message => message.LastAttemptedAt)
                    .Select(message => new
                    {
                        message.LastError,
                        message.ErrorType,
                        message.LastAttemptedAt
                    })
                    .FirstOrDefaultAsync(token)
                    .ConfigureAwait(false);

                summaries.Add(new OutboxFailureSummary
                {
                    ContractName = group.Key.ContractName,
                    ContractVersion = group.Key.ContractVersion,
                    FailedCount = group.Where(row => row.Status == OutboxStatus.Failed).Sum(row => row.Count),
                    DeadLetteredCount = group.Where(row => row.Status == OutboxStatus.DeadLettered).Sum(row => row.Count),
                    LastError = latest?.LastError,
                    LastErrorType = latest?.ErrorType,
                    LastFailedAt = latest?.LastAttemptedAt
                });
            }

            return (IReadOnlyList<OutboxFailureSummary>) summaries
                .OrderByDescending(summary => summary.LastFailedAt)
                .ThenBy(summary => summary.ContractName, StringComparer.Ordinal)
                .ToArray();
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<StoreSchemaInfo> GetSchemaInfoAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(StoreSchemaInfo.ForLogicalStore("outbox", 1));
    }

    /// <inheritdoc />
    public Task<OutboxMessagePage> QueryAsync(
        OutboxMessageFilter filter,
        OutboxMessagePageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);
        ValidatePageSize(pageRequest.PageSize);

        return ExecuteAsync(async (context, token) =>
        {
            var query = ApplyFilter(context.OutboxMessages.AsQueryable(), filter, EfCoreCollectionParameters.UseSingleParameter(context));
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
    public Task<int> PurgeAsync(OutboxMessageFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        return ExecuteAsync(async (context, token) =>
        {
            if (context is not DbContext dbContext)
            {
                throw new InvalidOperationException("Purge requires a DbContext-backed outbox database context.");
            }

            var query = ApplyFilter(context.OutboxMessages.AsQueryable(), filter, EfCoreCollectionParameters.UseSingleParameter(context));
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
                throw new InvalidOperationException("Lease renewal requires a DbContext-backed outbox database context.");
            }

            var provider = EfCoreProviderResolver.Resolve(dbContext, _options.LeaseProvider);
            var expiresAt = _useExplicitClock
                ? _timeProvider.GetUtcNow().Add(request.LeaseDuration)
                : provider == EfCoreStorageProvider.InMemory
                    ? request.RequestedExpiresAt
                    : (await EfCoreDatabaseClock.GetUtcNowAsync(dbContext, provider, token).ConfigureAwait(false))
                        .Add(request.LeaseDuration);

            var renewalQuery = dbContext.Set<OutboxMessageEntity>()
                .Where(message =>
                    message.Id == request.MessageId &&
                    message.Status == OutboxStatus.Publishing &&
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
                throw new InvalidOperationException("Lease release requires a DbContext-backed outbox database context.");
            }

            var releaseQuery = dbContext.Set<OutboxMessageEntity>()
                .Where(message =>
                    message.Id == request.MessageId &&
                    message.Status == OutboxStatus.Publishing &&
                    message.LeaseOwner == request.LeaseOwner &&
                    message.LeaseGeneration == request.LeaseGeneration);

            return await EfCoreDurableStoreOperations.ExecuteUpdateOrTrackAsync(
                dbContext,
                () => releaseQuery.ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(
                            message => message.Status,
                            message => message.LastError == null ? OutboxStatus.Pending : OutboxStatus.Failed)
                        .SetProperty(message => message.LeaseOwner, (string?) null)
                        .SetProperty(message => message.LeaseExpiresAt, (DateTimeOffset?) null)
                        .SetProperty(
                            message => message.AttemptCount,
                            message => message.AttemptCount > 0 ? message.AttemptCount - 1 : 0),
                    token),
                releaseQuery,
                entity =>
                {
                    entity.Status = entity.LastError == null ? OutboxStatus.Pending : OutboxStatus.Failed;
                    entity.LeaseOwner = null;
                    entity.LeaseExpiresAt = null;
                    entity.AttemptCount = Math.Max(0, entity.AttemptCount - 1);
                },
                token).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<bool> ReleaseByIdAsync(
        OutboxTargetedReleaseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LeaseOwner);

        var visibleAfter = request.VisibleAfter.ToUniversalTime();

        return ExecuteAsync(async (context, token) =>
        {
            if (context is not DbContext dbContext)
            {
                throw new InvalidOperationException("Lease release requires a DbContext-backed outbox database context.");
            }

            var releaseQuery = dbContext.Set<OutboxMessageEntity>()
                .Where(message =>
                    message.Id == request.MessageId &&
                    message.Status == OutboxStatus.Publishing &&
                    message.LeaseOwner == request.LeaseOwner &&
                    message.LeaseGeneration == request.LeaseGeneration);

            return await EfCoreDurableStoreOperations.ExecuteUpdateOrTrackAsync(
                dbContext,
                () => releaseQuery.ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(
                            message => message.Status,
                            message => message.LastError == null ? OutboxStatus.Pending : OutboxStatus.Failed)
                        .SetProperty(message => message.LeaseOwner, (string?) null)
                        .SetProperty(message => message.LeaseExpiresAt, (DateTimeOffset?) null)
                        .SetProperty(
                            message => message.AttemptCount,
                            message => message.AttemptCount > 0 ? message.AttemptCount - 1 : 0)
                        .SetProperty(message => message.VisibleAfter, (DateTimeOffset?) visibleAfter),
                    token),
                releaseQuery,
                entity =>
                {
                    entity.Status = entity.LastError == null ? OutboxStatus.Pending : OutboxStatus.Failed;
                    entity.LeaseOwner = null;
                    entity.LeaseExpiresAt = null;
                    entity.AttemptCount = Math.Max(0, entity.AttemptCount - 1);
                    entity.VisibleAfter = visibleAfter;
                },
                token).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OutboxEnvelope>> LeasePendingAsync(
        OutboxLeaseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.BatchSize, 0);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LeaseOwner);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.LeaseDuration, TimeSpan.Zero);

        if (request.MaxPerTenant is { } maxPerTenant)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxPerTenant, 0);
        }

        return await ExecuteAsync(async (context, token) =>
        {
            if (context is not DbContext dbContext)
            {
                throw new InvalidOperationException("Leasing requires a DbContext-backed outbox database context.");
            }

            var provider = EfCoreProviderResolver.Resolve(dbContext, _options.LeaseProvider);

            if (provider == EfCoreStorageProvider.InMemory)
            {
                var effectiveRequest = _useExplicitClock ? request with { Now = _timeProvider.GetUtcNow() } : request;
                return await LeasePendingInMemoryAsync(context, effectiveRequest, token).ConfigureAwait(false);
            }

            var databaseNow = _useExplicitClock
                ? _timeProvider.GetUtcNow()
                : await EfCoreDatabaseClock.GetUtcNowAsync(dbContext, provider, token).ConfigureAwait(false);
            var databaseRequest = request with { Now = databaseNow };

            if (provider == EfCoreStorageProvider.Sqlite)
            {
                return await LeasePendingSqliteAsync(dbContext, context, databaseRequest, token).ConfigureAwait(false);
            }

            if (databaseRequest.MaxPerTenant is { } cappedMaxPerTenant)
            {
                return await LeasePendingCappedRelationalAsync(dbContext, context, databaseRequest, cappedMaxPerTenant, token)
                    .ConfigureAwait(false);
            }

            return await LeasePendingRelationalAsync(dbContext, provider, databaseRequest, token).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OutboxEnvelope>> LeaseByIdAsync(
        OutboxTargetedLeaseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.MessageIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LeaseOwner);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.LeaseDuration, TimeSpan.Zero);

        if (request.MessageIds.Count == 0)
        {
            return [];
        }

        return await ExecuteAsync(async (context, token) =>
        {
            if (context is not DbContext dbContext)
            {
                throw new InvalidOperationException("Leasing requires a DbContext-backed outbox database context.");
            }

            var provider = EfCoreProviderResolver.Resolve(dbContext, _options.LeaseProvider);

            if (provider == EfCoreStorageProvider.InMemory)
            {
                var effectiveRequest = _useExplicitClock ? request with { Now = _timeProvider.GetUtcNow() } : request;
                return await LeaseByIdInMemoryAsync(context, effectiveRequest, token).ConfigureAwait(false);
            }

            var databaseNow = _useExplicitClock
                ? _timeProvider.GetUtcNow()
                : await EfCoreDatabaseClock.GetUtcNowAsync(dbContext, provider, token).ConfigureAwait(false);
            var databaseRequest = request with { Now = databaseNow };

            if (provider == EfCoreStorageProvider.Sqlite)
            {
                return await LeaseByIdSqliteAsync(dbContext, context, databaseRequest, token).ConfigureAwait(false);
            }

            return await LeaseByIdRelationalAsync(dbContext, databaseRequest, token).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<PersistResult> PersistAsync(IReadOnlyList<OutboxEnvelope> envelopes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelopes);

        if (envelopes.Count == 0)
        {
            return Task.FromResult(PersistResult.Empty);
        }

        return ExecuteAsync(async (context, token) =>
        {
            List<OutboxEnvelope>? published = null;
            List<OutboxEnvelope>? failed = null;
            List<OutboxEnvelope>? deadLettered = null;

            foreach (var envelope in envelopes)
            {
                switch (envelope.Status)
                {
                    case OutboxStatus.Published:
                        (published ??= []).Add(envelope);
                        break;

                    case OutboxStatus.Failed:
                        (failed ??= []).Add(envelope);
                        break;

                    case OutboxStatus.DeadLettered:
                        (deadLettered ??= []).Add(envelope);
                        break;

                    default:
                        throw new InvalidOperationException(
                            $"Envelope '{envelope.Id}' has unexpected status '{envelope.Status}' in PersistAsync. " +
                            "Only Published, Failed, and DeadLettered are valid outcomes.");
                }
            }

            var persistedMessageIds = new HashSet<Guid>();

            if (published is not null)
            {
                persistedMessageIds.UnionWith(await ApplyPublishedAsync(context, published, token).ConfigureAwait(false));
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
    public async Task<OutboxAppendResult> AddAsync(OutboxEnvelope envelope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        return await ExecuteAsync(async (context, token) =>
        {
            var local = FindLocalEntity(context, envelope.Id, envelope.TenantId, envelope.IdempotencyKey);

            if (local is not null)
            {
                ThrowIfCrossTenantMessageIdMatch(envelope, local);
                ThrowIfStrictConflict(envelope, local);
                return new OutboxAppendResult(ToEnvelope(local), OutboxEnqueueOutcome.AlreadyEnqueued);
            }

            var existing = await FindExistingEntityAsync(context, envelope.Id, envelope.TenantId, envelope.IdempotencyKey, token).ConfigureAwait(false);

            if (existing is not null)
            {
                ThrowIfCrossTenantMessageIdMatch(envelope, existing);
                ThrowIfStrictConflict(envelope, existing);
                return new OutboxAppendResult(ToEnvelope(existing), OutboxEnqueueOutcome.AlreadyEnqueued);
            }

            var entity = ToEntity(envelope);
            context.OutboxMessages.Add(entity);

            if (!_saveChangesOnAdd)
            {
                return new OutboxAppendResult(ToEnvelope(entity), OutboxEnqueueOutcome.Enqueued);
            }

            try
            {
                await SaveChangesAsync(context, token).ConfigureAwait(false);
                await ReloadEntityAsync(context, entity, token).ConfigureAwait(false);
                return new OutboxAppendResult(ToEnvelope(entity), OutboxEnqueueOutcome.Enqueued);
            }
            catch (DbUpdateException ex)
            {
                var stored = await FindExistingEntityAsync(context, envelope.Id, envelope.TenantId, envelope.IdempotencyKey, token).ConfigureAwait(false);

                if (stored is null)
                {
                    throw;
                }

                if (!EfCoreUniqueViolation.IsUniqueViolation(ex))
                {
                    DetachFailedInsert(context, entity);
                    throw;
                }

                ThrowIfCrossTenantMessageIdMatch(envelope, stored);
                ThrowIfStrictConflict(envelope, stored);
                DetachFailedInsert(context, entity);
                return new OutboxAppendResult(ToEnvelope(stored), OutboxEnqueueOutcome.AlreadyEnqueued);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OutboxAppendResult>> AddBatchAsync(
        IReadOnlyList<OutboxEnvelope> envelopes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelopes);

        if (envelopes.Count == 0)
        {
            return [];
        }

        return await ExecuteAsync(async (context, token) =>
        {
            var results = new OutboxAppendResult[envelopes.Count];
            var pending = new List<(int Index, OutboxEnvelope Envelope)>();
            var seenIds = new Dictionary<Guid, OutboxEnvelope>();
            var seenIdempotencyKeys = new Dictionary<string, OutboxEnvelope>(StringComparer.Ordinal);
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
                    results[index] = new OutboxAppendResult(duplicateById, OutboxEnqueueOutcome.AlreadyEnqueued);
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
                    results[index] = new OutboxAppendResult(duplicateByKey, OutboxEnqueueOutcome.AlreadyEnqueued);
                    continue;
                }

                var local = FindLocalEntity(context, envelope.Id, envelope.TenantId, envelope.IdempotencyKey);

                if (local is not null)
                {
                    ThrowIfCrossTenantMessageIdMatch(envelope, local);
                    ThrowIfStrictConflict(envelope, local);
                    results[index] = new OutboxAppendResult(ToEnvelope(local), OutboxEnqueueOutcome.AlreadyEnqueued);
                    RememberBatchResult(seenIds, seenIdempotencyKeys, envelope, results[index].Envelope);
                    continue;
                }

                var existing = await FindExistingEntityAsync(context, envelope.Id, envelope.TenantId, envelope.IdempotencyKey, token)
                    .ConfigureAwait(false);

                if (existing is not null)
                {
                    ThrowIfCrossTenantMessageIdMatch(envelope, existing);
                    ThrowIfStrictConflict(envelope, existing);
                    results[index] = new OutboxAppendResult(ToEnvelope(existing), OutboxEnqueueOutcome.AlreadyEnqueued);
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
                            $"An outbox message with idempotency key '{envelope.IdempotencyKey}' already exists in the batch.");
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
            context.OutboxMessages.AddRange(entities);

            void ApplyPendingResults()
            {
                for (var index = 0; index < pending.Count; index++)
                {
                    var stored = ToEnvelope(entities[index]);
                    results[pending[index].Index] = new OutboxAppendResult(stored, OutboxEnqueueOutcome.Enqueued);
                    RememberBatchResult(seenIds, seenIdempotencyKeys, pending[index].Envelope, stored);
                }

                foreach (var (duplicateIndex, sourceIndex) in pendingAliases)
                {
                    results[duplicateIndex] = new OutboxAppendResult(
                        results[sourceIndex].Envelope,
                        OutboxEnqueueOutcome.AlreadyEnqueued);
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
            catch (DbUpdateException ex)
            {
                foreach (var entity in entities)
                {
                    DetachFailedInsert(context, entity);
                }

                var missing = new List<(int Index, OutboxEnvelope Envelope)>();

                foreach (var (index, envelope) in pending)
                {
                    var stored = await FindExistingEntityAsync(context, envelope.Id, envelope.TenantId, envelope.IdempotencyKey, token)
                        .ConfigureAwait(false);

                    if (stored is null)
                    {
                        missing.Add((index, envelope));
                        continue;
                    }

                    ThrowIfCrossTenantMessageIdMatch(envelope, stored);
                    ThrowIfStrictConflict(envelope, stored);
                    results[index] = new OutboxAppendResult(ToEnvelope(stored), OutboxEnqueueOutcome.AlreadyEnqueued);
                    RememberBatchResult(seenIds, seenIdempotencyKeys, envelope, results[index].Envelope);
                }

                if (missing.Count == 0)
                {
                    if (!EfCoreUniqueViolation.IsUniqueViolation(ex))
                    {
                        throw;
                    }
                }
                else
                {
                    var retryEntities = missing.Select(entry => ToEntity(entry.Envelope)).ToList();
                    context.OutboxMessages.AddRange(retryEntities);

                    try
                    {
                        await SaveChangesAsync(context, token).ConfigureAwait(false);

                        for (var retryIndex = 0; retryIndex < retryEntities.Count; retryIndex++)
                        {
                            await ReloadEntityAsync(context, retryEntities[retryIndex], token).ConfigureAwait(false);
                            var stored = ToEnvelope(retryEntities[retryIndex]);
                            results[missing[retryIndex].Index] = new OutboxAppendResult(stored, OutboxEnqueueOutcome.Enqueued);
                            RememberBatchResult(seenIds, seenIdempotencyKeys, missing[retryIndex].Envelope, stored);
                        }
                    }
                    catch (DbUpdateException retryEx)
                    {
                        foreach (var retryEntity in retryEntities)
                        {
                            DetachFailedInsert(context, retryEntity);
                        }

                        var stillMissing = 0;

                        foreach (var (index, envelope) in missing)
                        {
                            var stored = await FindExistingEntityAsync(context, envelope.Id, envelope.TenantId, envelope.IdempotencyKey, token)
                                .ConfigureAwait(false);

                            if (stored is null)
                            {
                                stillMissing++;
                                continue;
                            }

                            ThrowIfCrossTenantMessageIdMatch(envelope, stored);
                            ThrowIfStrictConflict(envelope, stored);
                            results[index] = new OutboxAppendResult(ToEnvelope(stored), OutboxEnqueueOutcome.AlreadyEnqueued);
                            RememberBatchResult(seenIds, seenIdempotencyKeys, envelope, results[index].Envelope);
                        }

                        if (stillMissing > 0)
                        {
                            throw new InvalidOperationException(
                                "The outbox batch insert failed and the existing message could not be found.",
                                retryEx);
                        }

                        if (!EfCoreUniqueViolation.IsUniqueViolation(retryEx))
                        {
                            throw;
                        }
                    }
                }

                foreach (var (duplicateIndex, sourceIndex) in pendingAliases)
                {
                    results[duplicateIndex] = new OutboxAppendResult(
                        results[sourceIndex].Envelope,
                        OutboxEnqueueOutcome.AlreadyEnqueued);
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
    ///     A store bound to <paramref name="context" /> where <see cref="AddAsync(OutboxEnvelope, CancellationToken)" />
    ///     stages inserts and defers commit to the caller's <c>SaveChanges</c> call.
    /// </returns>
    public ITransactionalOutboxStore UseExistingDbContext<TContext>(TContext context)
        where TContext : DbContext, IOutboxDbContext
    {
        ArgumentNullException.ThrowIfNull(context);
        return new EfCoreOutboxStore(context, _options, false, _timeProvider);
    }

    /// <summary>
    ///     Applies published status for one or more envelopes.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="envelopes">The published envelopes to persist.</param>
    /// <param name="cancellationToken">A token that cancels the update.</param>
    /// <returns>The message identifiers updated under the lease guard.</returns>
    private async Task<HashSet<Guid>> ApplyPublishedAsync(
        IOutboxDbContext context,
        IReadOnlyList<OutboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        if (context is not DbContext dbContext)
        {
            throw new InvalidOperationException("Terminal persist requires a DbContext-backed outbox database context.");
        }

        if (!EfCoreBulkUpdateCapabilities.SupportsExecuteUpdate(dbContext))
        {
            return await ApplyPublishedTrackedAsync(context, envelopes, cancellationToken).ConfigureAwait(false);
        }

        var persistedMessageIds = new HashSet<Guid>();

        foreach (var envelope in envelopes)
        {
            var publishedAt = envelope.PublishedAt ?? TerminalFallbackNow;

            var affected = await dbContext.Set<OutboxMessageEntity>()
                .Where(message =>
                    message.Id == envelope.Id &&
                    message.Status == OutboxStatus.Publishing &&
                    message.LeaseOwner == envelope.LeaseOwner &&
                    message.LeaseGeneration == envelope.LeaseGeneration)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(message => message.Status, OutboxStatus.Published)
                        .SetProperty(message => message.LeaseOwner, (string?) null)
                        .SetProperty(message => message.LastLeaseOwner, envelope.LeaseOwner)
                        .SetProperty(message => message.LeaseExpiresAt, (DateTimeOffset?) null)
                        .SetProperty(message => message.LastError, (string?) null)
                        .SetProperty(message => message.ErrorType, (string?) null)
                        .SetProperty(message => message.PublishedAt, publishedAt),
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
    ///     Applies published status using tracked entities for providers without bulk update support.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="envelopes">The published envelopes to persist.</param>
    /// <param name="cancellationToken">A token that cancels the update.</param>
    /// <returns>The message identifiers updated under the lease guard.</returns>
    /// <remarks>
    ///     Each row saves separately so a re-lease committed after the tracked load skips only that row through the
    ///     lease-generation concurrency token instead of failing the whole batch.
    /// </remarks>
    private async Task<HashSet<Guid>> ApplyPublishedTrackedAsync(
        IOutboxDbContext context,
        IReadOnlyList<OutboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        var envelopeById = envelopes.ToDictionary(envelope => envelope.Id);

        var entities = await context.OutboxMessages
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
    ///     Applies failed status and retry metadata for one or more envelopes.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="envelopes">The failed envelopes to persist.</param>
    /// <param name="cancellationToken">A token that cancels the update.</param>
    /// <returns>The message identifiers updated under the lease guard.</returns>
    private async Task<HashSet<Guid>> ApplyFailedAsync(
        IOutboxDbContext context,
        IReadOnlyList<OutboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        if (context is not DbContext dbContext)
        {
            throw new InvalidOperationException("Terminal persist requires a DbContext-backed outbox database context.");
        }

        if (!EfCoreBulkUpdateCapabilities.SupportsExecuteUpdate(dbContext))
        {
            return await ApplyFailedTrackedAsync(context, envelopes, cancellationToken).ConfigureAwait(false);
        }

        var persistedMessageIds = new HashSet<Guid>();

        foreach (var envelope in envelopes)
        {
            var affected = await dbContext.Set<OutboxMessageEntity>()
                .Where(message =>
                    message.Id == envelope.Id &&
                    message.Status == OutboxStatus.Publishing &&
                    message.LeaseOwner == envelope.LeaseOwner &&
                    message.LeaseGeneration == envelope.LeaseGeneration)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(message => message.Status, OutboxStatus.Failed)
                        .SetProperty(message => message.VisibleAfter, envelope.VisibleAfter)
                        .SetProperty(message => message.AttemptCount, envelope.AttemptCount)
                        .SetProperty(message => message.LeaseOwner, (string?) null)
                        .SetProperty(message => message.LastLeaseOwner, envelope.LeaseOwner)
                        .SetProperty(message => message.LeaseExpiresAt, (DateTimeOffset?) null)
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
        IOutboxDbContext context,
        IReadOnlyList<OutboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        var envelopeById = envelopes.ToDictionary(envelope => envelope.Id);

        var entities = await context.OutboxMessages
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
        IOutboxDbContext context,
        IReadOnlyList<OutboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        if (context is not DbContext dbContext)
        {
            throw new InvalidOperationException("Terminal persist requires a DbContext-backed outbox database context.");
        }

        if (!EfCoreBulkUpdateCapabilities.SupportsExecuteUpdate(dbContext))
        {
            return await ApplyDeadLetteredTrackedAsync(context, envelopes, cancellationToken).ConfigureAwait(false);
        }

        var persistedMessageIds = new HashSet<Guid>();

        foreach (var envelope in envelopes)
        {
            var affected = await dbContext.Set<OutboxMessageEntity>()
                .Where(message =>
                    message.Id == envelope.Id &&
                    message.Status == OutboxStatus.Publishing &&
                    message.LeaseOwner == envelope.LeaseOwner &&
                    message.LeaseGeneration == envelope.LeaseGeneration)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(message => message.Status, OutboxStatus.DeadLettered)
                        .SetProperty(message => message.AttemptCount, envelope.AttemptCount)
                        .SetProperty(message => message.LeaseOwner, (string?) null)
                        .SetProperty(message => message.LastLeaseOwner, envelope.LeaseOwner)
                        .SetProperty(message => message.LeaseExpiresAt, (DateTimeOffset?) null)
                        .SetProperty(message => message.LastError, envelope.LastError)
                        .SetProperty(message => message.ErrorType, envelope.ErrorType)
                        .SetProperty(message => message.FirstFailedAt, message => message.FirstFailedAt ?? envelope.FirstFailedAt)
                        .SetProperty(message => message.DeadLetteredAt, envelope.DeadLetteredAt ?? TerminalFallbackNow),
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
        IOutboxDbContext context,
        IReadOnlyList<OutboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        var envelopeById = envelopes.ToDictionary(envelope => envelope.Id);

        var entities = await context.OutboxMessages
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
    private static bool CanApplyInFlightTerminalState(OutboxMessageEntity entity, OutboxEnvelope envelope)
    {
        return entity.Status == OutboxStatus.Publishing &&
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
        IOutboxDbContext context,
        OutboxMessageEntity entity,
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
    private static void DetachConflictedEntity(IOutboxDbContext context, OutboxMessageEntity entity)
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
        Func<IOutboxDbContext, CancellationToken, Task<TResult>> action,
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
            throw new InvalidOperationException("The outbox store is not configured with a context factory.");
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
    private static async ValueTask DisposeContextAsync(IOutboxDbContext context)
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
        Func<IOutboxDbContext, CancellationToken, Task> action,
        CancellationToken cancellationToken)
    {
        return ExecuteAsync(async (context, token) =>
        {
            await action(context, token).ConfigureAwait(false);
            return true;
        }, cancellationToken);
    }

    /// <summary>
    ///     Leases messages using a supported relational provider dialect.
    /// </summary>
    /// <param name="dbContext">The database context.</param>
    /// <param name="provider">The resolved storage provider.</param>
    /// <param name="request">The lease request.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The leased message envelopes.</returns>
    private async Task<IReadOnlyList<OutboxEnvelope>> LeasePendingRelationalAsync(
        DbContext dbContext,
        EfCoreStorageProvider provider,
        OutboxLeaseRequest request,
        CancellationToken cancellationToken)
    {
        var leaseExpiresAt = request.Now.Add(request.LeaseDuration);
        var staleCutoff = request.Now.Add(-request.LeaseDuration);

        var rows = provider switch
        {
            EfCoreStorageProvider.PostgreSql => await EfCoreRelationalLeaseExecutor
                .LeasePostgreSqlAsync<OutboxMessageLeaseRow>(
                    dbContext,
                    EfCoreLeaseComponent.Outbox,
                    provider,
                    _options.SchemaName,
                    _options.TableName,
                    (int) OutboxStatus.Pending,
                    (int) OutboxStatus.Failed,
                    request.Now,
                    (int) OutboxStatus.Publishing,
                    request.BatchSize,
                    request.LeaseOwner,
                    leaseExpiresAt,
                    request.TenantId,
                    staleCutoff,
                    cancellationToken)
                .ConfigureAwait(false),
            EfCoreStorageProvider.SqlServer => await EfCoreRelationalLeaseExecutor
                .LeaseSqlServerAsync<OutboxMessageLeaseRow>(
                    dbContext,
                    EfCoreLeaseComponent.Outbox,
                    provider,
                    _options.SchemaName,
                    _options.TableName,
                    (int) OutboxStatus.Pending,
                    (int) OutboxStatus.Failed,
                    request.Now,
                    (int) OutboxStatus.Publishing,
                    request.BatchSize,
                    request.LeaseOwner,
                    leaseExpiresAt,
                    request.TenantId,
                    staleCutoff,
                    cancellationToken)
                .ConfigureAwait(false),
            EfCoreStorageProvider.MySql => await EfCoreRelationalLeaseExecutor
                .LeaseMySqlAsync<OutboxMessageLeaseRow>(
                    dbContext,
                    EfCoreLeaseComponent.Outbox,
                    provider,
                    _options.SchemaName,
                    _options.TableName,
                    (int) OutboxStatus.Pending,
                    (int) OutboxStatus.Failed,
                    request.Now,
                    (int) OutboxStatus.Publishing,
                    request.BatchSize,
                    request.LeaseOwner,
                    leaseExpiresAt,
                    request.TenantId,
                    staleCutoff,
                    cancellationToken)
                .ConfigureAwait(false),
            _ => throw new NotSupportedException(
                $"Outbox leasing is not supported for Entity Framework provider '{provider}'.")
        };

        return rows.Select(ToEnvelope).ToArray();
    }

    /// <summary>
    ///     Leases messages on a relational provider with at most a configured number of envelopes per tenant.
    /// </summary>
    /// <param name="dbContext">The database context.</param>
    /// <param name="context">The LiteBus outbox context.</param>
    /// <param name="request">The lease request.</param>
    /// <param name="maxPerTenant">The most envelopes of one tenant this lease call returns.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The envelopes claimed by this call.</returns>
    /// <remarks>
    ///     The provider-specific lease statements claim the oldest rows without tenant grouping, so the capped path
    ///     selects candidates with a provider-neutral query and claims each selected row with its own guarded update:
    ///     the affected row count proves the claim, and a concurrent lease that flipped the row first makes this
    ///     update match nothing. The selection reads the eligible backlog oldest first because a busy tenant can hold
    ///     the oldest rows past any fixed lookahead window.
    /// </remarks>
    private static async Task<IReadOnlyList<OutboxEnvelope>> LeasePendingCappedRelationalAsync(
        DbContext dbContext,
        IOutboxDbContext context,
        OutboxLeaseRequest request,
        int maxPerTenant,
        CancellationToken cancellationToken)
    {
        var now = request.Now;
        var leaseExpiresAt = request.Now.Add(request.LeaseDuration);
        var staleCutoff = request.Now.Add(-request.LeaseDuration);
        var pendingStatus = OutboxStatus.Pending;
        var failedStatus = OutboxStatus.Failed;
        var publishingStatus = OutboxStatus.Publishing;
        var tenantId = request.TenantId;
        var normalizedTenantId = tenantId is null ? null : EfCoreIdempotencyResolution.NormalizeTenantId(tenantId);
        var leaseOwner = request.LeaseOwner;

        var eligibleKeys = await context.OutboxMessages
            .AsNoTracking()
            .Where(message =>
                (tenantId == null || message.TenantId == normalizedTenantId) &&
                ((message.Status == pendingStatus || message.Status == failedStatus) && (message.VisibleAfter == null || message.VisibleAfter <= now) ||
                 message.Status == publishingStatus && message.LeaseExpiresAt != null && message.LeaseExpiresAt <= now ||
                 message.Status == publishingStatus && message.LeaseExpiresAt == null && message.CreatedAt < staleCutoff))
            .OrderBy(message => message.CreatedAt)
            .ThenBy(message => message.Id)
            .Select(message => new { message.Id, message.TenantId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var selected = SelectCappedCandidates(eligibleKeys, static key => key.TenantId, request.BatchSize, maxPerTenant);
        var leased = new List<OutboxEnvelope>(selected.Count);

        foreach (var candidate in selected)
        {
            var messageId = candidate.Id;

            var affected = await dbContext.Set<OutboxMessageEntity>()
                .Where(message =>
                    message.Id == messageId &&
                    (tenantId == null || message.TenantId == normalizedTenantId) &&
                    ((message.Status == pendingStatus || message.Status == failedStatus) && (message.VisibleAfter == null || message.VisibleAfter <= now) ||
                     message.Status == publishingStatus && message.LeaseExpiresAt != null && message.LeaseExpiresAt <= now ||
                     message.Status == publishingStatus && message.LeaseExpiresAt == null && message.CreatedAt < staleCutoff))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(message => message.Status, OutboxStatus.Publishing)
                        .SetProperty(message => message.LeaseOwner, leaseOwner)
                        .SetProperty(message => message.LastLeaseOwner, leaseOwner)
                        .SetProperty(message => message.LeaseExpiresAt, leaseExpiresAt)
                        .SetProperty(message => message.LeaseGeneration, message => message.LeaseGeneration + 1)
                        .SetProperty(message => message.AttemptCount, message => message.AttemptCount + 1)
                        .SetProperty(message => message.LastAttemptedAt, now),
                    cancellationToken)
                .ConfigureAwait(false);

            if (affected == 0)
            {
                continue;
            }

            var entity = await dbContext.Set<OutboxMessageEntity>()
                .AsNoTracking()
                .SingleOrDefaultAsync(message => message.Id == messageId, cancellationToken)
                .ConfigureAwait(false);

            if (entity is not null)
            {
                leased.Add(ToEnvelope(entity));
            }
        }

        return leased;
    }

    /// <summary>
    ///     Selects the oldest eligible candidates with at most a configured number of envelopes per tenant.
    /// </summary>
    /// <typeparam name="TCandidate">The candidate type.</typeparam>
    /// <param name="eligible">The eligible candidates ordered oldest first.</param>
    /// <param name="tenantSelector">Selects the stored tenant identifier of one candidate.</param>
    /// <param name="batchSize">The maximum number of candidates to select.</param>
    /// <param name="maxPerTenant">The most candidates selected for one tenant.</param>
    /// <returns>The selected candidates in their original order.</returns>
    /// <remarks>
    ///     Tenants compare by normalized identifier, so unscoped candidates share one tenant budget. Candidates past
    ///     their tenant budget are skipped without ending the scan, so a later candidate of another tenant still fills
    ///     the batch.
    /// </remarks>
    private static List<TCandidate> SelectCappedCandidates<TCandidate>(
        List<TCandidate> eligible,
        Func<TCandidate, string?> tenantSelector,
        int batchSize,
        int maxPerTenant)
    {
        var selected = new List<TCandidate>(Math.Min(batchSize, eligible.Count));
        var leasedPerTenant = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var candidate in eligible)
        {
            if (selected.Count >= batchSize)
            {
                break;
            }

            var tenantKey = EfCoreIdempotencyResolution.NormalizeTenantId(tenantSelector(candidate));
            leasedPerTenant.TryGetValue(tenantKey, out var leased);

            if (leased >= maxPerTenant)
            {
                continue;
            }

            leasedPerTenant[tenantKey] = leased + 1;
            selected.Add(candidate);
        }

        return selected;
    }

    /// <summary>
    ///     Leases messages using in-memory queries guarded by a process lock.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="request">The lease request.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The leased message envelopes.</returns>
    private async Task<IReadOnlyList<OutboxEnvelope>> LeasePendingInMemoryAsync(
        IOutboxDbContext context,
        OutboxLeaseRequest request,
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
    ///     Leases messages from the in-memory or SQLite provider inside the in-process lease lock.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="request">The lease request.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The leased message envelopes.</returns>
    private async Task<IReadOnlyList<OutboxEnvelope>> LeasePendingInMemoryCoreAsync(
        IOutboxDbContext context,
        OutboxLeaseRequest request,
        CancellationToken cancellationToken)
    {
        var now = request.Now;
        var leaseExpiresAt = request.Now.Add(request.LeaseDuration);
        var staleCutoff = request.Now.Add(-request.LeaseDuration);
        var pendingStatus = OutboxStatus.Pending;
        var failedStatus = OutboxStatus.Failed;
        var publishingStatus = OutboxStatus.Publishing;
        var tenantId = request.TenantId;
        var normalizedTenantId = tenantId is null ? null : EfCoreIdempotencyResolution.NormalizeTenantId(tenantId);

        var eligible = context.OutboxMessages.Where(message =>
            (tenantId == null || message.TenantId == normalizedTenantId) &&
            ((message.Status == pendingStatus || message.Status == failedStatus) && (message.VisibleAfter == null || message.VisibleAfter <= now) ||
             message.Status == publishingStatus && message.LeaseExpiresAt != null && message.LeaseExpiresAt <= now ||
             message.Status == publishingStatus && message.LeaseExpiresAt == null && message.CreatedAt < staleCutoff));

        List<OutboxMessageEntity> candidates;

        if (request.MaxPerTenant is { } maxPerTenant)
        {
            var ordered = await eligible
                .OrderBy(message => message.CreatedAt)
                .ThenBy(message => message.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            candidates = SelectCappedCandidates(ordered, static message => message.TenantId, request.BatchSize, maxPerTenant);
        }
        else
        {
            candidates = await eligible
                .OrderBy(message => message.CreatedAt)
                .Take(request.BatchSize)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }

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
    /// <param name="context">The LiteBus outbox context.</param>
    /// <param name="request">The lease request.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The rows claimed by this transaction.</returns>
    private async Task<IReadOnlyList<OutboxEnvelope>> LeasePendingSqliteAsync(
        DbContext dbContext,
        IOutboxDbContext context,
        OutboxLeaseRequest request,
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
            EfCoreLeaseComponent.Outbox,
            qualifiedTableName,
            tenantId is not null,
            request.MaxPerTenant is not null);

        var usesTicks = dbContext.Model
            .FindEntityType(typeof(OutboxMessageEntity))?
            .FindProperty(nameof(OutboxMessageEntity.CreatedAt))?
            .GetValueConverter()?
            .ProviderClrType == typeof(long);

        object nowValue = usesTicks ? request.Now.UtcTicks : request.Now;
        object expiresAtValue = usesTicks ? leaseExpiresAt.UtcTicks : leaseExpiresAt;
        object staleCutoffValue = usesTicks ? staleCutoff.UtcTicks : staleCutoff;

        List<object> parameters =
        [
            (int) OutboxStatus.Pending,
            (int) OutboxStatus.Failed,
            nowValue,
            (int) OutboxStatus.Publishing,
            request.BatchSize,
            request.LeaseOwner,
            expiresAtValue,
            staleCutoffValue
        ];

        if (tenantId is not null)
        {
            parameters.Add(tenantId);
        }

        if (request.MaxPerTenant is { } maxPerTenant)
        {
            parameters.Add(maxPerTenant);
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

            var entities = await dbContext.Set<OutboxMessageEntity>()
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
    ///     Leases listed messages on a relational provider with one atomic update per identifier.
    /// </summary>
    /// <param name="dbContext">The database context.</param>
    /// <param name="request">The targeted lease request.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The envelopes claimed by this call.</returns>
    /// <remarks>
    ///     Each identifier updates in its own statement guarded by the claim predicate, so the affected row count
    ///     proves the claim: a concurrent lease flips the row to an active lease first and this update matches
    ///     nothing. A single update over the whole list could not attribute rows back to this caller, because a
    ///     reload by owner and expiry would also return rows a concurrent lease with the same owner claimed. The
    ///     per-identifier equality predicate carries no caller-sized collection, so SQL Server never sees an
    ///     identifier list that would need <see cref="EfCoreCollectionParameters" /> bounding.
    /// </remarks>
    private static async Task<IReadOnlyList<OutboxEnvelope>> LeaseByIdRelationalAsync(
        DbContext dbContext,
        OutboxTargetedLeaseRequest request,
        CancellationToken cancellationToken)
    {
        var now = request.Now;
        var leaseExpiresAt = request.Now.Add(request.LeaseDuration);
        var staleCutoff = request.Now.Add(-request.LeaseDuration);
        var pendingStatus = OutboxStatus.Pending;
        var failedStatus = OutboxStatus.Failed;
        var publishingStatus = OutboxStatus.Publishing;
        var tenantId = request.TenantId;
        var normalizedTenantId = tenantId is null ? null : EfCoreIdempotencyResolution.NormalizeTenantId(tenantId);
        var leaseOwner = request.LeaseOwner;

        var leased = new List<OutboxEnvelope>();

        foreach (var messageId in request.MessageIds)
        {
            var affected = await dbContext.Set<OutboxMessageEntity>()
                .Where(message =>
                    message.Id == messageId &&
                    (tenantId == null || message.TenantId == normalizedTenantId) &&
                    ((message.Status == pendingStatus || message.Status == failedStatus) ||
                     message.Status == publishingStatus && message.LeaseExpiresAt != null && message.LeaseExpiresAt <= now ||
                     message.Status == publishingStatus && message.LeaseExpiresAt == null && message.CreatedAt < staleCutoff))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(message => message.Status, OutboxStatus.Publishing)
                        .SetProperty(message => message.LeaseOwner, leaseOwner)
                        .SetProperty(message => message.LastLeaseOwner, leaseOwner)
                        .SetProperty(message => message.LeaseExpiresAt, leaseExpiresAt)
                        .SetProperty(message => message.LeaseGeneration, message => message.LeaseGeneration + 1)
                        .SetProperty(message => message.AttemptCount, message => message.AttemptCount + 1)
                        .SetProperty(message => message.LastAttemptedAt, now),
                    cancellationToken)
                .ConfigureAwait(false);

            if (affected == 0)
            {
                continue;
            }

            var entity = await dbContext.Set<OutboxMessageEntity>()
                .AsNoTracking()
                .SingleOrDefaultAsync(message => message.Id == messageId, cancellationToken)
                .ConfigureAwait(false);

            if (entity is not null)
            {
                leased.Add(ToEnvelope(entity));
            }
        }

        return leased;
    }

    /// <summary>
    ///     Leases listed messages using in-memory queries guarded by a process lock.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="request">The targeted lease request.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The envelopes claimed by this call.</returns>
    private async Task<IReadOnlyList<OutboxEnvelope>> LeaseByIdInMemoryAsync(
        IOutboxDbContext context,
        OutboxTargetedLeaseRequest request,
        CancellationToken cancellationToken)
    {
        await InMemoryLeaseLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await LeaseByIdInMemoryCoreAsync(context, request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            InMemoryLeaseLock.Release();
        }
    }

    /// <summary>
    ///     Leases listed messages from the in-memory or SQLite provider inside the in-process lease lock.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="request">The targeted lease request.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The envelopes claimed by this call.</returns>
    private async Task<IReadOnlyList<OutboxEnvelope>> LeaseByIdInMemoryCoreAsync(
        IOutboxDbContext context,
        OutboxTargetedLeaseRequest request,
        CancellationToken cancellationToken)
    {
        var now = request.Now;
        var leaseExpiresAt = request.Now.Add(request.LeaseDuration);
        var staleCutoff = request.Now.Add(-request.LeaseDuration);
        var pendingStatus = OutboxStatus.Pending;
        var failedStatus = OutboxStatus.Failed;
        var publishingStatus = OutboxStatus.Publishing;
        var tenantId = request.TenantId;
        var normalizedTenantId = tenantId is null ? null : EfCoreIdempotencyResolution.NormalizeTenantId(tenantId);
        var messageIds = request.MessageIds;

        var identifiers = EfCoreCollectionParameters.UseSingleParameter(context)
            ? context.OutboxMessages.Where(message => EF.Parameter(messageIds).Contains(message.Id))
            : context.OutboxMessages.Where(message => messageIds.Contains(message.Id));

        var candidates = await identifiers
            .Where(message =>
                (tenantId == null || message.TenantId == normalizedTenantId) &&
                ((message.Status == pendingStatus || message.Status == failedStatus) ||
                 message.Status == publishingStatus && message.LeaseExpiresAt != null && message.LeaseExpiresAt <= now ||
                 message.Status == publishingStatus && message.LeaseExpiresAt == null && message.CreatedAt < staleCutoff))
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
    ///     Leases listed SQLite rows atomically inside a <c>BEGIN IMMEDIATE</c> transaction with a single
    ///     <c>UPDATE ... WHERE message_id IN (...) RETURNING</c> statement.
    /// </summary>
    /// <param name="dbContext">The SQLite database context.</param>
    /// <param name="context">The LiteBus outbox context.</param>
    /// <param name="request">The targeted lease request.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The rows claimed by this transaction.</returns>
    private async Task<IReadOnlyList<OutboxEnvelope>> LeaseByIdSqliteAsync(
        DbContext dbContext,
        IOutboxDbContext context,
        OutboxTargetedLeaseRequest request,
        CancellationToken cancellationToken)
    {
        _ = context;

        var targetIds = request.MessageIds.Distinct().ToArray();

        if (targetIds.Length == 0)
        {
            return [];
        }

        var leaseExpiresAt = request.Now.Add(request.LeaseDuration);
        var staleCutoff = request.Now.Add(-request.LeaseDuration);
        var tenantId = request.TenantId is null
            ? null
            : EfCoreIdempotencyResolution.NormalizeTenantId(request.TenantId);
        var qualifiedTableName = EfCoreRelationalTableQualifier.Qualify(
            EfCoreStorageProvider.Sqlite,
            _options.SchemaName,
            _options.TableName);
        var sql = EfCoreSqliteLeaseSql.BuildLeaseById(
            EfCoreLeaseComponent.Outbox,
            qualifiedTableName,
            tenantId is not null,
            targetIds.Length);

        var usesTicks = dbContext.Model
            .FindEntityType(typeof(OutboxMessageEntity))?
            .FindProperty(nameof(OutboxMessageEntity.CreatedAt))?
            .GetValueConverter()?
            .ProviderClrType == typeof(long);

        object nowValue = usesTicks ? request.Now.UtcTicks : request.Now;
        object expiresAtValue = usesTicks ? leaseExpiresAt.UtcTicks : leaseExpiresAt;
        object staleCutoffValue = usesTicks ? staleCutoff.UtcTicks : staleCutoff;

        var parameters = new List<object>(8 + targetIds.Length)
        {
            (int) OutboxStatus.Pending,
            (int) OutboxStatus.Failed,
            nowValue,
            (int) OutboxStatus.Publishing,
            request.LeaseOwner,
            expiresAtValue,
            staleCutoffValue
        };

        if (tenantId is not null)
        {
            parameters.Add(tenantId);
        }

        foreach (var targetId in targetIds)
        {
            parameters.Add(targetId);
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

            var entities = await dbContext.Set<OutboxMessageEntity>()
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
    ///     Finds a tracked outbox row matching the message identifier or idempotency key.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="messageId">The message identifier.</param>
    /// <param name="tenantId">The tenant identifier.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <returns>The tracked entity when found; otherwise, <see langword="null" />.</returns>
    private static OutboxMessageEntity? FindLocalEntity(
        IOutboxDbContext context,
        Guid messageId,
        string? tenantId,
        string? idempotencyKey)
    {
        var normalizedTenantId = EfCoreIdempotencyResolution.NormalizeTenantId(tenantId);

        return context.OutboxMessages.Local.FirstOrDefault(message =>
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
        Dictionary<Guid, OutboxEnvelope> seenIds,
        Dictionary<string, OutboxEnvelope> seenIdempotencyScopes,
        OutboxEnvelope envelope,
        OutboxEnvelope result)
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
    ///     Finds an existing outbox row by message id or tenant-scoped idempotency key.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="messageId">The message identifier from the attempted insert.</param>
    /// <param name="tenantId">The tenant identifier from the attempted insert.</param>
    /// <param name="idempotencyKey">The optional idempotency key from the attempted insert.</param>
    /// <param name="cancellationToken">A token that cancels the lookup.</param>
    /// <returns>The existing entity when found; otherwise, <see langword="null" />.</returns>
    private static async Task<OutboxMessageEntity?> FindExistingEntityAsync(
        IOutboxDbContext context,
        Guid messageId,
        string? tenantId,
        string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return await context.OutboxMessages
                .AsNoTracking()
                .SingleOrDefaultAsync(message => message.Id == messageId, cancellationToken)
                .ConfigureAwait(false);
        }

        var normalizedTenantId = EfCoreIdempotencyResolution.NormalizeTenantId(tenantId);

        return await context.OutboxMessages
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
    /// <param name="context">The outbox database context.</param>
    /// <param name="cancellationToken">A token that cancels the save operation.</param>
    /// <returns>The number of state entries written to the database.</returns>
    private static Task<int> SaveChangesAsync(IOutboxDbContext context, CancellationToken cancellationToken)
    {
        if (context is not DbContext dbContext)
        {
            throw new InvalidOperationException("The outbox database context must inherit from DbContext.");
        }

        return dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    ///     Reloads a tracked entity from the database so provider-specific columns return canonical values.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="entity">The entity to reload.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that represents the asynchronous reload operation.</returns>
    private static async Task ReloadEntityAsync(
        IOutboxDbContext context,
        OutboxMessageEntity entity,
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
    private static void DetachFailedInsert(IOutboxDbContext context, OutboxMessageEntity entity)
    {
        if (context is DbContext dbContext)
        {
            dbContext.Entry(entity).State = EntityState.Detached;
        }
    }

    /// <summary>
    ///     Maps a persisted entity to an outbox envelope.
    /// </summary>
    /// <param name="entity">The entity to map.</param>
    /// <returns>The mapped envelope.</returns>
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
            LeaseOwner = entity.LeaseOwner,
            LeaseGeneration = entity.LeaseGeneration,
            LeaseExpiresAt = entity.LeaseExpiresAt,
            LastError = entity.LastError,
            CorrelationId = entity.CorrelationId,
            CausationId = entity.CausationId,
            TenantId = entity.TenantId,
            IdempotencyKey = entity.IdempotencyKey,
            TraceContext = EfCoreJsonTextNormalizer.Normalize(entity.TraceContext),
            PublishedAt = entity.PublishedAt,
            LastAttemptedAt = entity.LastAttemptedAt,
            FirstFailedAt = entity.FirstFailedAt,
            DeadLetteredAt = entity.DeadLetteredAt,
            LastLeaseOwner = entity.LastLeaseOwner,
            ErrorType = entity.ErrorType
        };
    }

    /// <summary>
    ///     Maps a lease SQL row to an outbox envelope.
    /// </summary>
    /// <param name="row">The row returned by PostgreSQL lease SQL.</param>
    /// <returns>The mapped envelope.</returns>
    private static OutboxEnvelope ToEnvelope(OutboxMessageLeaseRow row)
    {
        return new OutboxEnvelope
        {
            Id = row.Id,
            ContractName = row.ContractName,
            ContractVersion = row.ContractVersion,
            Payload = row.Payload,
            Topic = row.Topic,
            Handler = row.Handler,
            CreatedAt = row.CreatedAt,
            VisibleAfter = row.VisibleAfter,
            Status = (OutboxStatus) row.Status,
            AttemptCount = row.AttemptCount,
            LeaseOwner = row.LeaseOwner,
            LeaseGeneration = row.LeaseGeneration,
            LeaseExpiresAt = row.LeaseExpiresAt,
            LastError = row.LastError,
            CorrelationId = row.CorrelationId,
            CausationId = row.CausationId,
            TenantId = row.TenantId,
            IdempotencyKey = row.IdempotencyKey,
            TraceContext = EfCoreJsonTextNormalizer.Normalize(row.TraceContext),
            LastAttemptedAt = row.LastAttemptedAt,
            FirstFailedAt = row.FirstFailedAt,
            DeadLetteredAt = row.DeadLetteredAt,
            LastLeaseOwner = row.LastLeaseOwner,
            ErrorType = row.ErrorType
        };
    }

    /// <summary>
    ///     Maps an outbox envelope to a persistence entity for insert.
    /// </summary>
    /// <param name="envelope">The envelope to map.</param>
    /// <returns>The mapped entity.</returns>
    private static OutboxMessageEntity ToEntity(OutboxEnvelope envelope)
    {
        return new OutboxMessageEntity
        {
            Id = envelope.Id,
            ContractName = envelope.ContractName,
            ContractVersion = envelope.ContractVersion,
            Payload = envelope.Payload,
            Topic = envelope.Topic,
            Handler = envelope.Handler,
            CreatedAt = envelope.CreatedAt,
            VisibleAfter = envelope.VisibleAfter,
            Status = envelope.Status,
            AttemptCount = envelope.AttemptCount,
            LeaseOwner = envelope.LeaseOwner,
            LeaseGeneration = envelope.LeaseGeneration,
            LeaseExpiresAt = envelope.LeaseExpiresAt,
            LastError = envelope.LastError,
            CorrelationId = envelope.CorrelationId,
            CausationId = envelope.CausationId,
            TenantId = EfCoreIdempotencyResolution.NormalizeTenantId(envelope.TenantId),
            IdempotencyKey = envelope.IdempotencyKey,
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
        OutboxMessageEntity entity,
        OutboxEnvelope envelope,
        DateTimeOffset? leasedAt = null)
    {
        entity.Status = envelope.Status;
        entity.VisibleAfter = envelope.VisibleAfter;
        entity.AttemptCount = envelope.AttemptCount;
        entity.LeaseGeneration = envelope.LeaseGeneration;

        entity.LeaseOwner = envelope.Status is OutboxStatus.Published or OutboxStatus.Failed or OutboxStatus.DeadLettered
            ? null
            : envelope.LeaseOwner;

        entity.LeaseExpiresAt = envelope.Status is OutboxStatus.Published or OutboxStatus.Failed or OutboxStatus.DeadLettered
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

        entity.DeadLetteredAt = envelope.Status == OutboxStatus.DeadLettered
            ? envelope.DeadLetteredAt ?? TerminalFallbackNow
            : envelope.DeadLetteredAt;

        if (envelope.Status == OutboxStatus.Publishing && leasedAt is not null)
        {
            entity.LastAttemptedAt = leasedAt;
        }

        if (envelope.Status == OutboxStatus.Published)
        {
            entity.PublishedAt = envelope.PublishedAt ?? TerminalFallbackNow;
        }
    }

    /// <summary>
    ///     Applies optional outbox message filters to an Entity Framework query.
    /// </summary>
    /// <param name="query">The outbox messages to filter.</param>
    /// <param name="filter">The optional predicates applied to stored rows.</param>
    /// <param name="singleCollectionParameter">
    ///     Whether the message-id list is sent as one collection parameter, as <see cref="EfCoreCollectionParameters" /> decides.
    /// </param>
    /// <returns>The filtered query.</returns>
    private static IQueryable<OutboxMessageEntity> ApplyFilter(
        IQueryable<OutboxMessageEntity> query,
        OutboxMessageFilter filter,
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

        if (!string.IsNullOrWhiteSpace(filter.Topic))
        {
            query = query.Where(message => message.Topic == filter.Topic);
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
            var normalizedTenantId = EfCoreIdempotencyResolution.NormalizeTenantId(filter.TenantId);
            query = query.Where(message => message.TenantId == normalizedTenantId);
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
    /// <param name="query">The outbox messages to page.</param>
    /// <param name="cursor">The opaque cursor from a previous page.</param>
    /// <returns>The query positioned after the supplied cursor.</returns>
    private static IQueryable<OutboxMessageEntity> ApplyCursor(
        IQueryable<OutboxMessageEntity> query,
        string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return query;
        }

        if (!OutboxMessagePageCursor.TryDecode(cursor, out var cursorCreatedAt, out var cursorMessageId))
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
    private static OutboxMessagePage BuildPage(List<OutboxEnvelope> envelopes, int pageSize)
    {
        var hasMore = envelopes.Count > pageSize;
        var items = hasMore ? envelopes.Take(pageSize).ToList() : envelopes;

        var nextCursor = hasMore
            ? OutboxMessagePageCursor.Encode(items[^1].CreatedAt, items[^1].Id)
            : null;

        return new OutboxMessagePage(items, hasMore, nextCursor);
    }

    /// <summary>
    ///     Validates that the requested page size is positive.
    /// </summary>
    /// <param name="pageSize">The requested page size.</param>
    private static void ValidatePageSize(int pageSize)
    {
        if (pageSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize), pageSize, "Page size must be greater than zero.");
        }
    }

    /// <summary>
    ///     Copies status filters into a primitive array that Entity Framework can translate.
    /// </summary>
    /// <param name="statuses">The optional status filter values.</param>
    /// <returns>The copied status values, or <see langword="null" /> when status is not filtered.</returns>
    private static int[]? MaterializeStatusFilter(IReadOnlyList<OutboxStatus>? statuses)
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
    private sealed class OutboxMessageLeaseRow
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
        ///     Gets or sets the topic column.
        /// </summary>
        [Column("topic")]
        public string? Topic { get; set; }

        /// <summary>
        ///     Gets or sets the addressed handler column.
        /// </summary>
        [Column("handler")]
        public string? Handler { get; set; }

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
        ///     Gets or sets the status column stored as an integer.
        /// </summary>
        [Column("status")]
        public int Status { get; set; }

        /// <summary>
        ///     Gets or sets the attempt count column.
        /// </summary>
        [Column("attempt_count")]
        public int AttemptCount { get; set; }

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
    private static void ThrowIfCrossTenantMessageIdMatch(OutboxEnvelope envelope, OutboxMessageEntity existing)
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
    ///     Throws when a batch message identifier already exists for another tenant.
    /// </summary>
    /// <param name="envelope">The envelope attempted for insert.</param>
    /// <param name="existing">The envelope already resolved in the batch.</param>
    /// <exception cref="IdempotencyConflictException">
    ///     The resolved envelope shares the message id but belongs to a different tenant.
    /// </exception>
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
    ///     Throws when a duplicate idempotency key or message identifier is rejected under strict conflict mode.
    /// </summary>
    /// <param name="envelope">The envelope attempted for insert.</param>
    /// <param name="existing">The conflicting entity already stored or tracked by the context.</param>
    private static void ThrowIfStrictConflict(OutboxEnvelope envelope, OutboxMessageEntity existing)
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
                EfCoreIdempotencyResolution.NormalizeTenantId(envelope.TenantId),
                EfCoreIdempotencyResolution.NormalizeTenantId(existing.TenantId),
                StringComparison.Ordinal))
        {
            return;
        }

        throw new IdempotencyConflictException(
            $"An outbox message with idempotency key '{envelope.IdempotencyKey}' or message id '{envelope.Id}' already exists.");
    }

    /// <summary>
    ///     Throws when a batch duplicate is rejected under strict conflict mode.
    /// </summary>
    /// <param name="envelope">The envelope attempted for insert.</param>
    /// <param name="existing">The envelope already resolved in the batch.</param>
    private static void ThrowIfStrictConflict(OutboxEnvelope envelope, OutboxEnvelope existing)
    {
        if (envelope.IdempotencyConflictMode == IdempotencyConflictMode.Strict &&
            (envelope.Id != existing.Id ||
             !string.Equals(envelope.ContractName, existing.ContractName, StringComparison.Ordinal) ||
             envelope.ContractVersion != existing.ContractVersion ||
             !string.Equals(envelope.Payload, existing.Payload, StringComparison.Ordinal) ||
             !string.Equals(envelope.Topic, existing.Topic, StringComparison.Ordinal) ||
             !string.Equals(envelope.Handler, existing.Handler, StringComparison.Ordinal) ||
             !string.Equals(envelope.IdempotencyKey, existing.IdempotencyKey, StringComparison.Ordinal) ||
             !string.Equals(envelope.CorrelationId, existing.CorrelationId, StringComparison.Ordinal) ||
             !string.Equals(envelope.CausationId, existing.CausationId, StringComparison.Ordinal) ||
             !string.Equals(
                 EfCoreIdempotencyResolution.NormalizeTenantId(envelope.TenantId),
                 EfCoreIdempotencyResolution.NormalizeTenantId(existing.TenantId),
                 StringComparison.Ordinal)))
        {
            throw new IdempotencyConflictException(
                $"An outbox message with idempotency key '{envelope.IdempotencyKey}' or message id '{envelope.Id}' already exists.");
        }
    }
}
