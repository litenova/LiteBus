using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Saga.Abstractions;
using LiteBus.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore.Stores;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Saga.Storage.EntityFrameworkCore;

/// <summary>
///     Entity Framework Core durable saga store with optimistic concurrency on <see cref="SagaStateEntity.OptimisticLockVersion" />.
/// </summary>
/// <typeparam name="TContext">The application database context type implementing <see cref="ISagaDbContext" />.</typeparam>
public sealed class EfCoreSagaStore<TContext> : ISagaStore
    where TContext : DbContext, ISagaDbContext
{
    /// <summary>
    ///     Serializes in-memory saga mutations across all store instances in the current process.
    /// </summary>
    private static readonly SemaphoreSlim InMemoryLock = new(1, 1);

    /// <summary>
    ///     Creates a database context for each store operation.
    /// </summary>
    private readonly Func<CancellationToken, Task<TContext>> _contextFactory;

    /// <summary>
    ///     The serializer used to convert saga state objects to and from JSON.
    /// </summary>
    private readonly IMessageSerializer _serializer;

    /// <summary>
    ///     The validated saga store options.
    /// </summary>
    private readonly EntityFrameworkCoreSagaStoreOptions _options;

    /// <summary>
    ///     The clock used to stamp creation and update timestamps.
    /// </summary>
    private readonly TimeProvider _clock;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreSagaStore{TContext}" /> class using an EF Core context factory.
    /// </summary>
    /// <param name="dbContextFactory">The factory that creates one context per store operation.</param>
    /// <param name="serializer">The serializer used to convert saga state objects to JSON.</param>
    /// <param name="options">Optional saga store options.</param>
    /// <param name="clock">Optional clock used to stamp creation and update timestamps.</param>
    public EfCoreSagaStore(
        IDbContextFactory<TContext> dbContextFactory,
        IMessageSerializer serializer,
        EntityFrameworkCoreSagaStoreOptions? options = null,
        TimeProvider? clock = null)
        : this(
            token => dbContextFactory?.CreateDbContextAsync(token)
                ?? throw new ArgumentNullException(nameof(dbContextFactory)),
            serializer,
            options,
            clock)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreSagaStore{TContext}" /> class using a custom context factory delegate.
    /// </summary>
    /// <param name="contextFactory">The delegate that creates one context per store operation.</param>
    /// <param name="serializer">The serializer used to convert saga state objects to JSON.</param>
    /// <param name="options">Optional saga store options.</param>
    /// <param name="clock">Optional clock used to stamp creation and update timestamps.</param>
    public EfCoreSagaStore(
        Func<CancellationToken, Task<TContext>> contextFactory,
        IMessageSerializer serializer,
        EntityFrameworkCoreSagaStoreOptions? options = null,
        TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);
        ArgumentNullException.ThrowIfNull(serializer);

        options ??= new EntityFrameworkCoreSagaStoreOptions();
        options.Validate();

        _contextFactory = contextFactory;
        _serializer = serializer;
        _options = options;
        _clock = clock ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<SagaInstance<TState>?> LoadAsync<TState>(
        SagaCorrelation correlation,
        CancellationToken cancellationToken = default)
        where TState : class, new()
    {
        ArgumentNullException.ThrowIfNull(correlation);

        var tenantId = NormalizeTenantId(correlation.TenantId);
        var dbContext = await _contextFactory(cancellationToken).ConfigureAwait(false);

        await using (dbContext.ConfigureAwait(false))
        {
            var entity = await dbContext.Set<SagaStateEntity>()
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    state =>
                        state.CorrelationId == correlation.CorrelationId &&
                        state.SagaType == correlation.SagaDefinitionId &&
                        state.TenantId == tenantId,
                    cancellationToken)
                .ConfigureAwait(false);

            if (entity is null)
            {
                return null;
            }

            var state = await _serializer.DeserializeAsync(typeof(TState), entity.StateJson, cancellationToken).ConfigureAwait(false);

            if (state is not TState typedState)
            {
                throw new MessageSerializationException(
                    typeof(TState),
                    "deserialized",
                    new InvalidCastException(
                        $"Saga state payload deserialized to '{state?.GetType().FullName ?? "null"}' but '{typeof(TState).FullName}' was requested."));
            }

            return new SagaInstance<TState>
            {
                Correlation = correlation,
                State = typedState,
                Version = entity.OptimisticLockVersion,
                IsCompleted = entity.IsCompleted,
                LastAppliedMessageId = entity.LastAppliedMessageId
            };
        }
    }

    /// <inheritdoc />
    public async Task SaveAsync<TState>(
        SagaSaveItem<TState> item,
        CancellationToken cancellationToken = default)
        where TState : class, new()
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(item.State);
        ArgumentOutOfRangeException.ThrowIfNegative(item.ExpectedVersion);

        var now = _clock.GetUtcNow();
        var stateJson = await _serializer.SerializeAsync(item.State, cancellationToken).ConfigureAwait(false);
        var tenantId = NormalizeTenantId(item.Correlation.TenantId);

        var dbContext = await _contextFactory(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var provider = EfCoreProviderResolver.Resolve(dbContext, _options.Provider);

            if (provider == EfCoreStorageProvider.InMemory)
            {
                await SaveInMemoryAsync(dbContext, item, tenantId, stateJson, now, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (item.ExpectedVersion == 0)
            {
                dbContext.Set<SagaStateEntity>().Add(new SagaStateEntity
                {
                    CorrelationId = item.Correlation.CorrelationId,
                    SagaType = item.Correlation.SagaDefinitionId,
                    TenantId = tenantId,
                    StateJson = stateJson,
                    OptimisticLockVersion = 1,
                    IsCompleted = false,
                    LastAppliedMessageId = item.AppliedMessageId,
                    CreatedAt = now,
                    UpdatedAt = now
                });

                try
                {
                    await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    return;
                }
                catch (DbUpdateException exception) when (EfCoreUniqueViolation.IsUniqueViolation(exception))
                {
                    throw new SagaConcurrencyException(item.Correlation);
                }
            }

            var updated = await dbContext.Set<SagaStateEntity>()
                .Where(state =>
                    state.CorrelationId == item.Correlation.CorrelationId &&
                    state.SagaType == item.Correlation.SagaDefinitionId &&
                    state.TenantId == tenantId &&
                    state.OptimisticLockVersion == item.ExpectedVersion &&
                    !state.IsCompleted)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(state => state.StateJson, stateJson)
                        .SetProperty(state => state.OptimisticLockVersion, state => state.OptimisticLockVersion + 1)
                        .SetProperty(
                            state => state.LastAppliedMessageId,
                            state => item.AppliedMessageId ?? state.LastAppliedMessageId)
                        .SetProperty(state => state.UpdatedAt, now),
                    cancellationToken)
                .ConfigureAwait(false);

            if (updated == 0)
            {
                throw new SagaConcurrencyException(item.Correlation);
            }
        }
    }

    /// <inheritdoc />
    public async Task CompleteAsync(SagaCompleteItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentOutOfRangeException.ThrowIfNegative(item.ExpectedVersion);

        var now = _clock.GetUtcNow();
        var tenantId = NormalizeTenantId(item.Correlation.TenantId);

        var dbContext = await _contextFactory(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var provider = EfCoreProviderResolver.Resolve(dbContext, _options.Provider);

            if (provider == EfCoreStorageProvider.InMemory)
            {
                await CompleteInMemoryAsync(dbContext, item, tenantId, now, cancellationToken).ConfigureAwait(false);
                return;
            }

            var updated = await dbContext.Set<SagaStateEntity>()
                .Where(state =>
                    state.CorrelationId == item.Correlation.CorrelationId &&
                    state.SagaType == item.Correlation.SagaDefinitionId &&
                    state.TenantId == tenantId &&
                    state.OptimisticLockVersion == item.ExpectedVersion &&
                    !state.IsCompleted)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(state => state.IsCompleted, true)
                        .SetProperty(state => state.OptimisticLockVersion, state => state.OptimisticLockVersion + 1)
                        .SetProperty(state => state.LastAppliedMessageId, item.AppliedMessageId)
                        .SetProperty(state => state.UpdatedAt, now),
                    cancellationToken)
                .ConfigureAwait(false);

            if (updated == 0)
            {
                throw new SagaConcurrencyException(item.Correlation);
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SagaInstanceSummary>> QueryAsync(
        SagaQueryFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(filter.Take, 0);

        var dbContext = await _contextFactory(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var query = dbContext.Set<SagaStateEntity>().AsNoTracking();

            if (filter.SagaDefinitionId is not null)
            {
                query = query.Where(state => state.SagaType == filter.SagaDefinitionId);
            }

            if (filter.CorrelationId is not null)
            {
                query = query.Where(state => state.CorrelationId == filter.CorrelationId);
            }

            if (filter.TenantId is not null)
            {
                var normalizedTenantId = NormalizeTenantId(filter.TenantId);
                query = query.Where(state => state.TenantId == normalizedTenantId);
            }

            if (filter.IsCompleted is not null)
            {
                var isCompleted = filter.IsCompleted.Value;
                query = query.Where(state => state.IsCompleted == isCompleted);
            }

            var rows = await query
                .OrderByDescending(state => state.UpdatedAt)
                .Take(filter.Take)
                .Select(state => new
                {
                    state.CorrelationId,
                    state.SagaType,
                    state.TenantId,
                    state.OptimisticLockVersion,
                    state.IsCompleted,
                    state.CreatedAt,
                    state.UpdatedAt
                })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<SagaInstanceSummary> results = new(rows.Count);

            foreach (var row in rows)
            {
                results.Add(new SagaInstanceSummary
                {
                    Correlation = new SagaCorrelation
                    {
                        CorrelationId = row.CorrelationId,
                        SagaDefinitionId = row.SagaType,
                        TenantId = string.IsNullOrEmpty(row.TenantId) ? null : row.TenantId
                    },
                    Version = row.OptimisticLockVersion,
                    IsCompleted = row.IsCompleted,
                    CreatedAt = row.CreatedAt,
                    UpdatedAt = row.UpdatedAt
                });
            }

            return results;
        }
    }

    /// <inheritdoc />
    public async Task<int> PurgeAsync(SagaPurgeFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        if (filter.Take is not null)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(filter.Take.Value, 0);
        }

        if (filter is
            {
                SagaDefinitionId: null,
                CorrelationId: null,
                TenantId: null,
                IsCompleted: null,
                CompletedBefore: null,
                Take: null
            })
        {
            throw new ArgumentException(
                "Saga purge requires at least one predicate or a Take limit; refusing to delete every saga row.",
                nameof(filter));
        }

        var dbContext = await _contextFactory(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var query = dbContext.Set<SagaStateEntity>().AsQueryable();

            if (filter.SagaDefinitionId is not null)
            {
                query = query.Where(state => state.SagaType == filter.SagaDefinitionId);
            }

            if (filter.CorrelationId is not null)
            {
                query = query.Where(state => state.CorrelationId == filter.CorrelationId);
            }

            if (filter.TenantId is not null)
            {
                var normalizedTenantId = NormalizeTenantId(filter.TenantId);
                query = query.Where(state => state.TenantId == normalizedTenantId);
            }

            if (filter.IsCompleted is not null)
            {
                var isCompleted = filter.IsCompleted.Value;
                query = query.Where(state => state.IsCompleted == isCompleted);
            }

            if (filter.CompletedBefore is not null)
            {
                var completedBefore = filter.CompletedBefore.Value;
                query = query.Where(state => state.IsCompleted && state.UpdatedAt < completedBefore);
            }

            if (filter.Take is not null)
            {
                query = query
                    .OrderBy(state => state.UpdatedAt)
                    .Take(filter.Take.Value);
            }

            return await EfCoreDurableStoreOperations.DeleteMatchingAsync(dbContext, query, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Saves saga state on the non-relational in-memory provider under a process-wide lock.
    /// </summary>
    /// <typeparam name="TState">The saga state type.</typeparam>
    /// <param name="dbContext">The in-memory database context.</param>
    /// <param name="item">The save item.</param>
    /// <param name="tenantId">The normalized tenant identifier.</param>
    /// <param name="stateJson">The serialized state JSON.</param>
    /// <param name="now">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the state has been saved.</returns>
    private static async Task SaveInMemoryAsync<TState>(
        DbContext dbContext,
        SagaSaveItem<TState> item,
        string tenantId,
        string stateJson,
        DateTimeOffset now,
        CancellationToken cancellationToken)
        where TState : class, new()
    {
        await InMemoryLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var existing = await dbContext.Set<SagaStateEntity>()
                .SingleOrDefaultAsync(
                    state =>
                        state.CorrelationId == item.Correlation.CorrelationId &&
                        state.SagaType == item.Correlation.SagaDefinitionId &&
                        state.TenantId == tenantId,
                    cancellationToken)
                .ConfigureAwait(false);

            if (item.ExpectedVersion == 0)
            {
                if (existing is not null)
                {
                    throw new SagaConcurrencyException(item.Correlation);
                }

                dbContext.Set<SagaStateEntity>().Add(new SagaStateEntity
                {
                    CorrelationId = item.Correlation.CorrelationId,
                    SagaType = item.Correlation.SagaDefinitionId,
                    TenantId = tenantId,
                    StateJson = stateJson,
                    OptimisticLockVersion = 1,
                    IsCompleted = false,
                    LastAppliedMessageId = item.AppliedMessageId,
                    CreatedAt = now,
                    UpdatedAt = now
                });

                await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return;
            }

            if (existing is null ||
                existing.OptimisticLockVersion != item.ExpectedVersion ||
                existing.IsCompleted)
            {
                throw new SagaConcurrencyException(item.Correlation);
            }

            existing.StateJson = stateJson;
            existing.OptimisticLockVersion += 1;
            existing.LastAppliedMessageId = item.AppliedMessageId ?? existing.LastAppliedMessageId;
            existing.UpdatedAt = now;

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new SagaConcurrencyException(item.Correlation);
            }
        }
        finally
        {
            InMemoryLock.Release();
        }
    }

    /// <summary>
    ///     Marks a saga completed on the non-relational in-memory provider under a process-wide lock.
    /// </summary>
    /// <param name="dbContext">The in-memory database context.</param>
    /// <param name="item">The completion item.</param>
    /// <param name="tenantId">The normalized tenant identifier.</param>
    /// <param name="now">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when completion has been recorded.</returns>
    private static async Task CompleteInMemoryAsync(
        DbContext dbContext,
        SagaCompleteItem item,
        string tenantId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await InMemoryLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var existing = await dbContext.Set<SagaStateEntity>()
                .SingleOrDefaultAsync(
                    state =>
                        state.CorrelationId == item.Correlation.CorrelationId &&
                        state.SagaType == item.Correlation.SagaDefinitionId &&
                        state.TenantId == tenantId,
                    cancellationToken)
                .ConfigureAwait(false);

            if (existing is null ||
                existing.OptimisticLockVersion != item.ExpectedVersion ||
                existing.IsCompleted)
            {
                throw new SagaConcurrencyException(item.Correlation);
            }

            existing.IsCompleted = true;
            existing.OptimisticLockVersion += 1;
            existing.LastAppliedMessageId = item.AppliedMessageId;
            existing.UpdatedAt = now;

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new SagaConcurrencyException(item.Correlation);
            }
        }
        finally
        {
            InMemoryLock.Release();
        }
    }

    /// <summary>
    ///     Normalizes tenant identifiers for composite primary-key storage.
    /// </summary>
    /// <param name="tenantId">The optional tenant identifier.</param>
    /// <returns>The normalized tenant identifier stored in saga rows.</returns>
    private static string NormalizeTenantId(string? tenantId)
    {
        return string.IsNullOrWhiteSpace(tenantId) ? string.Empty : tenantId;
    }
}
