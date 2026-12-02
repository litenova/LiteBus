using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Events.Abstractions;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Projections.Storage.EntityFrameworkCore;

/// <summary>
///     Entity Framework Core <see cref="IProjectionTransactionRunner" /> that applies each projection in its own database transaction.
/// </summary>
/// <typeparam name="TContext">The application database context type implementing <see cref="IProjectionDbContext" />.</typeparam>
/// <remarks>
///     <para>
///         The runner executes each projection in its own transaction, separate from the business write, so a
///         projection failure never rolls back the committed command. Deduplication keyed by
///         (<c>EventId</c>, <c>ProjectionName</c>) is claimed with an insert of
///         <see cref="ProjectionProcessedEventEntity" /> inside the exact same database transaction as the
///         read-model writes, which gives exactly-once effective semantics to accumulating projections.
///     </para>
///     <para>
///         Stateful projections retry on <see cref="DbUpdateConcurrencyException" /> with a fresh database context
///         that reloads current rows and re-runs the pure <c>Apply</c> function, up to
///         <see cref="ProjectionOptions.MaxConcurrencyRetries" /> retries. Monotonic version guards on
///         <see cref="ProjectionWrite{TReadModel, TKey}.UpsertIfNewer" /> and on versioned stateful results keep
///         out-of-order retries from regressing newer state.
///     </para>
///     <para>
///         Read models must be mapped in the application <see cref="DbContext" /> with a single primary key whose
///         type matches <c>TKey</c>, and they should be flat entities: replaced rows are copied with
///         <c>Entry.CurrentValues.SetValues</c> so concurrency tokens keep their loaded original values. A
///         <see cref="ProjectionWrite{TReadModel, TKey}.UpsertIfNewer" /> guard requires the read model to
///         implement <see cref="IVersionedReadModel" />; without it the write behaves as an unconditional upsert.
///     </para>
/// </remarks>
public sealed class EfCoreProjectionTransactionRunner<TContext> : IProjectionTransactionRunner
    where TContext : DbContext, IProjectionDbContext
{
    /// <summary>
    ///     Creates one database context per projection attempt so a conflicted attempt never poisons its retry.
    /// </summary>
    private readonly Func<CancellationToken, Task<TContext>> _contextFactory;

    /// <summary>
    ///     The validated store options carrying the provider override.
    /// </summary>
    private readonly EntityFrameworkCoreProjectionStoreOptions _storeOptions;

    /// <summary>
    ///     The validated execution behavior such as optimistic concurrency retry limits.
    /// </summary>
    private readonly ProjectionOptions _options;

    /// <summary>
    ///     The clock used to stamp processed-event markers.
    /// </summary>
    private readonly TimeProvider _clock;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreProjectionTransactionRunner{TContext}" /> class using an EF Core context factory.
    /// </summary>
    /// <param name="dbContextFactory">The factory that creates one context per projection attempt.</param>
    /// <param name="storeOptions">Optional projection store options.</param>
    /// <param name="options">Optional projection execution options.</param>
    /// <param name="clock">Optional clock used to stamp processed-event markers.</param>
    public EfCoreProjectionTransactionRunner(
        IDbContextFactory<TContext> dbContextFactory,
        EntityFrameworkCoreProjectionStoreOptions? storeOptions = null,
        ProjectionOptions? options = null,
        TimeProvider? clock = null)
        : this(
            async cancellationToken => await (dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory)))
                .CreateDbContextAsync(cancellationToken).ConfigureAwait(false),
            storeOptions,
            options,
            clock)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreProjectionTransactionRunner{TContext}" /> class using a custom context factory delegate.
    /// </summary>
    /// <param name="contextFactory">The delegate that creates one context per projection attempt.</param>
    /// <param name="storeOptions">Optional projection store options.</param>
    /// <param name="options">Optional projection execution options.</param>
    /// <param name="clock">Optional clock used to stamp processed-event markers.</param>
    public EfCoreProjectionTransactionRunner(
        Func<CancellationToken, Task<TContext>> contextFactory,
        EntityFrameworkCoreProjectionStoreOptions? storeOptions = null,
        ProjectionOptions? options = null,
        TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);

        storeOptions ??= new EntityFrameworkCoreProjectionStoreOptions();
        storeOptions.Validate();

        options ??= new ProjectionOptions();
        options.Validate();

        _contextFactory = contextFactory;
        _storeOptions = storeOptions;
        _options = options;
        _clock = clock ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task RunStatelessAsync<TReadModel, TKey, TEvent>(
        string projectionName,
        string eventId,
        IReadOnlyList<ProjectionWrite<TReadModel, TKey>> writes,
        CancellationToken cancellationToken = default)
        where TReadModel : class
        where TKey : notnull
        where TEvent : IEvent
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);
        ArgumentNullException.ThrowIfNull(writes);

        var attempts = Math.Max(1, _options.MaxConcurrencyRetries + 1);

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await ApplyStatelessAttemptAsync(projectionName, eventId, writes, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (DbUpdateConcurrencyException exception)
            {
                if (attempt >= attempts - 1)
                {
                    throw new ProjectionConcurrencyException(projectionName, exception);
                }
            }
        }
    }

    /// <inheritdoc />
    public async Task RunStatefulAsync<TReadModel, TKey, TEvent>(
        string projectionName,
        string eventId,
        IStatefulProjection<TReadModel, TKey, TEvent> projection,
        TEvent message,
        CancellationToken cancellationToken = default)
        where TReadModel : class
        where TKey : notnull
        where TEvent : IEvent
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(message);

        var attempts = Math.Max(1, _options.MaxConcurrencyRetries + 1);

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await ApplyStatefulAttemptAsync(projectionName, eventId, projection, message, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (DbUpdateConcurrencyException exception)
            {
                if (attempt >= attempts - 1)
                {
                    throw new ProjectionConcurrencyException(projectionName, exception);
                }
            }
        }
    }

    /// <summary>
    ///     Applies one stateless projection attempt inside its own database transaction.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="eventId">The unique event identifier used for deduplication.</param>
    /// <param name="writes">The ordered writes produced by the stateless projection.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the attempt commits or proves to be a redelivery.</returns>
    private async Task ApplyStatelessAttemptAsync<TReadModel, TKey>(
        string projectionName,
        string eventId,
        IReadOnlyList<ProjectionWrite<TReadModel, TKey>> writes,
        CancellationToken cancellationToken)
        where TReadModel : class
        where TKey : notnull
    {
        var dbContext = await _contextFactory(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            if (EfCoreProviderResolver.Resolve(dbContext, _storeOptions.Provider) == EfCoreStorageProvider.InMemory)
            {
                await ApplyStatelessWithoutTransactionAsync(dbContext, projectionName, eventId, writes, cancellationToken).ConfigureAwait(false);
                return;
            }

            using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (await IsAlreadyClaimedAsync(dbContext, projectionName, eventId, cancellationToken).ConfigureAwait(false))
                {
                    await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    return;
                }

                Claim(dbContext, projectionName, eventId);
                await ApplyWritesAsync(dbContext, projectionName, writes, cancellationToken).ConfigureAwait(false);

                await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                throw;
            }
            catch (DbUpdateException)
            {
                // A concurrent runner may have committed the same marker between the claim check and the save.
                // The transaction is rolled back first so the verification query runs outside an aborted transaction.
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);

                if (await IsAlreadyClaimedAsync(dbContext, projectionName, eventId, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                throw;
            }
        }
    }

    /// <summary>
    ///     Applies one stateful projection attempt inside its own database transaction.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <typeparam name="TEvent">The source event type.</typeparam>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="eventId">The unique event identifier used for deduplication.</param>
    /// <param name="projection">The pure stateful projection instance.</param>
    /// <param name="message">The event to apply.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the attempt commits or proves to be a redelivery.</returns>
    private async Task ApplyStatefulAttemptAsync<TReadModel, TKey, TEvent>(
        string projectionName,
        string eventId,
        IStatefulProjection<TReadModel, TKey, TEvent> projection,
        TEvent message,
        CancellationToken cancellationToken)
        where TReadModel : class
        where TKey : notnull
        where TEvent : IEvent
    {
        var dbContext = await _contextFactory(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            if (EfCoreProviderResolver.Resolve(dbContext, _storeOptions.Provider) == EfCoreStorageProvider.InMemory)
            {
                await ApplyStatefulWithoutTransactionAsync(dbContext, projectionName, eventId, projection, message, cancellationToken).ConfigureAwait(false);
                return;
            }

            using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (await IsAlreadyClaimedAsync(dbContext, projectionName, eventId, cancellationToken).ConfigureAwait(false))
                {
                    await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    return;
                }

                Claim(dbContext, projectionName, eventId);
                await ApplyStatefulWritesAsync(dbContext, projectionName, projection, message, cancellationToken).ConfigureAwait(false);

                await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                throw;
            }
            catch (DbUpdateException)
            {
                // A concurrent runner may have committed the same marker between the claim check and the save.
                // The transaction is rolled back first so the verification query runs outside an aborted transaction.
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);

                if (await IsAlreadyClaimedAsync(dbContext, projectionName, eventId, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                throw;
            }
        }
    }

    /// <summary>
    ///     Applies one stateless projection attempt without an explicit transaction for the non-relational in-memory provider.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="eventId">The unique event identifier used for deduplication.</param>
    /// <param name="writes">The ordered writes produced by the stateless projection.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the attempt saves or proves to be a redelivery.</returns>
    /// <remarks>
    ///     The in-memory provider supports no transactions, so the claim and the writes save in one call without
    ///     atomicity. Relational providers always run through the transactional attempt instead.
    /// </remarks>
    private async Task ApplyStatelessWithoutTransactionAsync<TReadModel, TKey>(
        TContext dbContext,
        string projectionName,
        string eventId,
        IReadOnlyList<ProjectionWrite<TReadModel, TKey>> writes,
        CancellationToken cancellationToken)
        where TReadModel : class
        where TKey : notnull
    {
        if (await IsAlreadyClaimedAsync(dbContext, projectionName, eventId, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        Claim(dbContext, projectionName, eventId);
        await ApplyWritesAsync(dbContext, projectionName, writes, cancellationToken).ConfigureAwait(false);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            if (await IsAlreadyClaimedAsync(dbContext, projectionName, eventId, cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            throw;
        }
    }

    /// <summary>
    ///     Applies one stateful projection attempt without an explicit transaction for the non-relational in-memory provider.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <typeparam name="TEvent">The source event type.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="eventId">The unique event identifier used for deduplication.</param>
    /// <param name="projection">The pure stateful projection instance.</param>
    /// <param name="message">The event to apply.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the attempt saves or proves to be a redelivery.</returns>
    /// <remarks>
    ///     The in-memory provider supports no transactions, so the claim and the writes save in one call without
    ///     atomicity. Relational providers always run through the transactional attempt instead.
    /// </remarks>
    private async Task ApplyStatefulWithoutTransactionAsync<TReadModel, TKey, TEvent>(
        TContext dbContext,
        string projectionName,
        string eventId,
        IStatefulProjection<TReadModel, TKey, TEvent> projection,
        TEvent message,
        CancellationToken cancellationToken)
        where TReadModel : class
        where TKey : notnull
        where TEvent : IEvent
    {
        if (await IsAlreadyClaimedAsync(dbContext, projectionName, eventId, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        Claim(dbContext, projectionName, eventId);
        await ApplyStatefulWritesAsync(dbContext, projectionName, projection, message, cancellationToken).ConfigureAwait(false);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            if (await IsAlreadyClaimedAsync(dbContext, projectionName, eventId, cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            throw;
        }
    }

    /// <summary>
    ///     Stages the deduplication marker for one event in the current transaction.
    /// </summary>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="eventId">The unique event identifier used for deduplication.</param>
    private void Claim(TContext dbContext, string projectionName, string eventId)
    {
        dbContext.Set<ProjectionProcessedEventEntity>().Add(new ProjectionProcessedEventEntity
        {
            EventId = eventId,
            ProjectionName = projectionName,
            ProcessedAt = _clock.GetUtcNow(),
        });
    }

    /// <summary>
    ///     Checks whether one event was already claimed by one projection.
    /// </summary>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="eventId">The unique event identifier used for deduplication.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true" /> when the marker row exists; otherwise, <see langword="false" />.</returns>
    private static async Task<bool> IsAlreadyClaimedAsync(
        TContext dbContext,
        string projectionName,
        string eventId,
        CancellationToken cancellationToken)
    {
        return await dbContext.Set<ProjectionProcessedEventEntity>().AsNoTracking()
            .AnyAsync(
                marker => marker.ProjectionName == projectionName && marker.EventId == eventId,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Stages every stateless write in tracking order so one save persists them together.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="writes">The ordered writes produced by the stateless projection.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when every write is staged.</returns>
    private static async Task ApplyWritesAsync<TReadModel, TKey>(
        TContext dbContext,
        string projectionName,
        IReadOnlyList<ProjectionWrite<TReadModel, TKey>> writes,
        CancellationToken cancellationToken)
        where TReadModel : class
        where TKey : notnull
    {
        foreach (var write in writes)
        {
            ArgumentNullException.ThrowIfNull(write);

            switch (write)
            {
                case ProjectionWrite<TReadModel, TKey>.Upsert upsert:
                    ArgumentNullException.ThrowIfNull(upsert.Value);
                    await UpsertAsync<TReadModel, TKey>(dbContext, upsert.Key, upsert.Value, cancellationToken).ConfigureAwait(false);
                    break;
                case ProjectionWrite<TReadModel, TKey>.UpsertIfNewer upsertIfNewer:
                    ArgumentNullException.ThrowIfNull(upsertIfNewer.Value);
                    await UpsertIfNewerAsync<TReadModel, TKey>(dbContext, upsertIfNewer.Key, upsertIfNewer.Value, upsertIfNewer.SourceVersion, cancellationToken).ConfigureAwait(false);
                    break;
                case ProjectionWrite<TReadModel, TKey>.Delete delete:
                    await DeleteAsync<TReadModel, TKey>(dbContext, delete.Key, cancellationToken).ConfigureAwait(false);
                    break;
                case ProjectionWrite<TReadModel, TKey>.DeleteWhere deleteWhere:
                    ArgumentNullException.ThrowIfNull(deleteWhere.Predicate);
                    await DeleteWhereAsync<TReadModel, TKey>(dbContext, deleteWhere.Predicate, cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    throw new InvalidOperationException(
                        $"Projection '{projectionName}' emitted an unknown write of type '{write.GetType().FullName}'.");
            }
        }
    }

    /// <summary>
    ///     Stages the updated rows of one stateful projection attempt by reloading current rows and re-running the pure apply.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <typeparam name="TEvent">The source event type.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="projection">The pure stateful projection instance.</param>
    /// <param name="message">The event to apply.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when every affected row is staged.</returns>
    private static async Task ApplyStatefulWritesAsync<TReadModel, TKey, TEvent>(
        TContext dbContext,
        string projectionName,
        IStatefulProjection<TReadModel, TKey, TEvent> projection,
        TEvent message,
        CancellationToken cancellationToken)
        where TReadModel : class
        where TKey : notnull
        where TEvent : IEvent
    {
        var keys = projection.KeysFor(message);

        if (keys is null)
        {
            throw new InvalidOperationException(
                $"Projection '{projectionName}' returned a null key list for event '{message.GetType().FullName}'. Return an empty list when no rows are affected.");
        }

        foreach (var key in keys)
        {
            ArgumentNullException.ThrowIfNull(key);

            var current = await LoadAsync<TReadModel, TKey>(dbContext, key, cancellationToken).ConfigureAwait(false);
            var next = projection.Apply(key, current, message);

            if (next is null)
            {
                if (current is not null)
                {
                    dbContext.Set<TReadModel>().Remove(current);
                }

                continue;
            }

            if (next is IVersionedReadModel nextVersioned &&
                current is IVersionedReadModel currentVersioned &&
                nextVersioned.SourceVersion < currentVersioned.SourceVersion)
            {
                continue;
            }

            if (current is null)
            {
                dbContext.Set<TReadModel>().Add(next);
            }
            else
            {
                dbContext.Entry(current).CurrentValues.SetValues(next);
            }
        }
    }

    /// <summary>
    ///     Loads one read-model row by its single primary key.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="key">The key of the row to load.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The tracked row, or <see langword="null" /> when absent.</returns>
    private static async Task<TReadModel?> LoadAsync<TReadModel, TKey>(
        TContext dbContext,
        TKey key,
        CancellationToken cancellationToken)
        where TReadModel : class
        where TKey : notnull
    {
        return await dbContext.Set<TReadModel>().FindAsync([key], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Inserts or unconditionally replaces one read-model row.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="key">The key of the row to store.</param>
    /// <param name="value">The read-model value to store.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the row is staged.</returns>
    private static async Task UpsertAsync<TReadModel, TKey>(
        TContext dbContext,
        TKey key,
        TReadModel value,
        CancellationToken cancellationToken)
        where TReadModel : class
        where TKey : notnull
    {
        var existing = await LoadAsync<TReadModel, TKey>(dbContext, key, cancellationToken).ConfigureAwait(false);

        if (existing is null)
        {
            dbContext.Set<TReadModel>().Add(value);
        }
        else
        {
            dbContext.Entry(existing).CurrentValues.SetValues(value);
        }
    }

    /// <summary>
    ///     Inserts or replaces one read-model row only when the incoming version is strictly newer than the stored one.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="key">The key of the row to store.</param>
    /// <param name="value">The read-model value to store.</param>
    /// <param name="sourceVersion">The monotonic source version guarding against out-of-order regression.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the row is staged or skipped as stale.</returns>
    /// <remarks>
    ///     The guard compares <paramref name="sourceVersion" /> against the stored row's
    ///     <see cref="IVersionedReadModel.SourceVersion" />. The row is stored as provided, so the value should
    ///     carry the same version. Rows whose stored type is not versioned are replaced unconditionally.
    /// </remarks>
    private static async Task UpsertIfNewerAsync<TReadModel, TKey>(
        TContext dbContext,
        TKey key,
        TReadModel value,
        long sourceVersion,
        CancellationToken cancellationToken)
        where TReadModel : class
        where TKey : notnull
    {
        var existing = await LoadAsync<TReadModel, TKey>(dbContext, key, cancellationToken).ConfigureAwait(false);

        if (existing is null)
        {
            dbContext.Set<TReadModel>().Add(value);
            return;
        }

        if (existing is IVersionedReadModel stored &&
            stored.SourceVersion >= sourceVersion)
        {
            return;
        }

        dbContext.Entry(existing).CurrentValues.SetValues(value);
    }

    /// <summary>
    ///     Deletes one read-model row when present.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="key">The key of the row to delete.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the deletion is staged.</returns>
    private static async Task DeleteAsync<TReadModel, TKey>(
        TContext dbContext,
        TKey key,
        CancellationToken cancellationToken)
        where TReadModel : class
        where TKey : notnull
    {
        var existing = await LoadAsync<TReadModel, TKey>(dbContext, key, cancellationToken).ConfigureAwait(false);

        if (existing is not null)
        {
            dbContext.Set<TReadModel>().Remove(existing);
        }
    }

    /// <summary>
    ///     Deletes every read-model row matching a filter expression.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="predicate">The filter expression identifying rows to delete.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the deletions are staged.</returns>
    private static async Task DeleteWhereAsync<TReadModel, TKey>(
        TContext dbContext,
        Expression<Func<TReadModel, bool>> predicate,
        CancellationToken cancellationToken)
        where TReadModel : class
        where TKey : notnull
    {
        var matches = await dbContext.Set<TReadModel>().Where(predicate).ToListAsync(cancellationToken).ConfigureAwait(false);

        if (matches.Count > 0)
        {
            dbContext.Set<TReadModel>().RemoveRange(matches);
        }
    }
}
