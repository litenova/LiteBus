using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Projections.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Projections.Storage.EntityFrameworkCore;

/// <summary>
///     Stages one stateless projection write list in tracking order so one save persists it together.
/// </summary>
internal static class EfCoreStatelessWriteApplier
{
    /// <summary>
    ///     Stages every stateless write in tracking order so one save persists them together.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="keyAccessors">The composite-key accessors for this composition.</param>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="writes">The ordered writes produced by the stateless projection.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when every write is staged.</returns>
    internal static async Task ApplyAsync<TContext, TReadModel, TKey>(TContext dbContext, ProjectionKeyAccessorRegistry keyAccessors,
        string projectionName, IReadOnlyList<ProjectionWrite<TReadModel, TKey>> writes, CancellationToken cancellationToken)
        where TContext : DbContext
        where TReadModel : class
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(keyAccessors);
        ArgumentNullException.ThrowIfNull(writes);

        foreach (var write in writes)
        {
            ArgumentNullException.ThrowIfNull(write);

            switch (write)
            {
                case ProjectionWrite<TReadModel, TKey>.Upsert upsert:
                    await UpsertAsync(dbContext, keyAccessors, upsert, false, cancellationToken).ConfigureAwait(false);
                    break;
                case ProjectionWrite<TReadModel, TKey>.InsertIfAbsent insertIfAbsent:
                    await UpsertAsync(dbContext, keyAccessors, insertIfAbsent, true, cancellationToken).ConfigureAwait(false);
                    break;
                case ProjectionWrite<TReadModel, TKey>.UpsertIfNewer upsertIfNewer:
                    await UpsertIfNewerAsync(dbContext, keyAccessors, upsertIfNewer, cancellationToken).ConfigureAwait(false);
                    break;
                case ProjectionWrite<TReadModel, TKey>.Delete delete:
                    ArgumentNullException.ThrowIfNull(delete);
                    var removed = await FindAsync<TContext, TReadModel, TKey>(dbContext, keyAccessors, delete.Key, cancellationToken).ConfigureAwait(false);
                    if (removed is not null)
                    {
                        dbContext.Set<TReadModel>().Remove(removed);
                    }

                    break;
                case ProjectionWrite<TReadModel, TKey>.DeleteWhere deleteWhere:
                    ArgumentNullException.ThrowIfNull(deleteWhere.Predicate);
                    var matches = await dbContext.Set<TReadModel>().Where(deleteWhere.Predicate).ToListAsync(cancellationToken).ConfigureAwait(false);
                    if (matches.Count > 0)
                    {
                        dbContext.Set<TReadModel>().RemoveRange(matches);
                    }

                    break;
                default:
                    throw new InvalidOperationException(
                        $"Projection '{projectionName}' emitted an unknown write of type '{write.GetType().FullName}'.");
            }
        }
    }

    /// <summary>
    ///     Inserts one read-model row, replacing the existing row unless <paramref name="insertOnly" /> keeps it.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="keyAccessors">The composite-key accessors for this composition.</param>
    /// <param name="upsert">The upsert or insert-if-absent write to stage.</param>
    /// <param name="insertOnly">The value indicating whether an existing row is kept instead of replaced.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the row is staged.</returns>
    /// <remarks>
    ///     Copying the incoming values stamps the guard with the value version when the read model implements
    ///     <see cref="IVersionedReadModel" />, on insert and on replace alike, so a later guarded write compares
    ///     against it. The other adapters apply the same rule.
    /// </remarks>
    private static async Task UpsertAsync<TContext, TReadModel, TKey>(TContext dbContext, ProjectionKeyAccessorRegistry keyAccessors,
        ProjectionWrite<TReadModel, TKey> upsert, bool insertOnly, CancellationToken cancellationToken)
        where TContext : DbContext
        where TReadModel : class
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(upsert);

        var (key, value) = upsert switch
        {
            ProjectionWrite<TReadModel, TKey>.Upsert staged => (staged.Key, staged.Value),
            ProjectionWrite<TReadModel, TKey>.InsertIfAbsent staged => (staged.Key, staged.Value),
            _ => throw new InvalidOperationException($"Projection staged an unknown upsert of type '{upsert.GetType().FullName}'."),
        };

        ArgumentNullException.ThrowIfNull(value);

        var existing = await FindAsync<TContext, TReadModel, TKey>(dbContext, keyAccessors, key, cancellationToken).ConfigureAwait(false);

        if (existing is null)
        {
            dbContext.Set<TReadModel>().Add(value);
            return;
        }

        if (RestoreStagedDeletion<TContext, TReadModel>(dbContext, existing) || !insertOnly)
        {
            dbContext.Entry(existing).CurrentValues.SetValues(value);
        }
    }

    /// <summary>
    ///     Inserts or replaces one read-model row only when its incoming version is strictly newer than the stored
    ///     one; rows whose stored type is not versioned are replaced unconditionally.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="keyAccessors">The composite-key accessors for this composition.</param>
    /// <param name="upsertIfNewer">The version-guarded write to stage.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the row is staged or skipped as stale.</returns>
    /// <remarks>
    ///     A staged guarded write stamps the explicit <paramref name="upsertIfNewer" /> version as the guard for
    ///     the row, matching the guard the other adapters store beside the payload.
    /// </remarks>
    private static async Task UpsertIfNewerAsync<TContext, TReadModel, TKey>(TContext dbContext, ProjectionKeyAccessorRegistry keyAccessors,
        ProjectionWrite<TReadModel, TKey>.UpsertIfNewer upsertIfNewer, CancellationToken cancellationToken)
        where TContext : DbContext
        where TReadModel : class
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(upsertIfNewer);
        ArgumentNullException.ThrowIfNull(upsertIfNewer.Value);

        var existing = await FindAsync<TContext, TReadModel, TKey>(dbContext, keyAccessors, upsertIfNewer.Key, cancellationToken).ConfigureAwait(false);

        if (existing is null)
        {
            dbContext.Set<TReadModel>().Add(upsertIfNewer.Value);
            StampSourceVersion(dbContext, upsertIfNewer.Value, upsertIfNewer.SourceVersion);
            return;
        }

        // A row deleted earlier in the same write list counts as absent, so the guarded write replaces it
        // without comparing versions against the staged deletion.
        if (RestoreStagedDeletion<TContext, TReadModel>(dbContext, existing))
        {
            dbContext.Entry(existing).CurrentValues.SetValues(upsertIfNewer.Value);
            StampSourceVersion(dbContext, existing, upsertIfNewer.SourceVersion);
            return;
        }

        if (existing is IVersionedReadModel stored &&
            stored.SourceVersion >= upsertIfNewer.SourceVersion)
        {
            return;
        }

        dbContext.Entry(existing).CurrentValues.SetValues(upsertIfNewer.Value);
        StampSourceVersion(dbContext, existing, upsertIfNewer.SourceVersion);
    }

    /// <summary>
    ///     Stamps the explicit guard version onto one tracked versioned read model.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <param name="dbContext">The database context tracking the entity.</param>
    /// <param name="entity">The tracked entity to stamp.</param>
    /// <param name="sourceVersion">The explicit monotonic source version guarding the row.</param>
    /// <remarks>
    ///     The other adapters keep the guard beside the payload, so a guarded write stores the explicit version
    ///     even when the value carries a different one. This adapter has only the mapped source version column,
    ///     so the stamp writes that column after the incoming values are copied. Entities that are not versioned,
    ///     and versioned entities without a mapped source version property, keep the copied value unchanged.
    /// </remarks>
    private static void StampSourceVersion<TContext, TReadModel>(TContext dbContext, TReadModel entity, long sourceVersion)
        where TContext : DbContext
        where TReadModel : class
    {
        if (entity is not IVersionedReadModel)
        {
            return;
        }

        var entry = dbContext.Entry(entity);

        if (entry.Metadata.FindProperty(nameof(IVersionedReadModel.SourceVersion)) is not null)
        {
            entry.Property(nameof(IVersionedReadModel.SourceVersion)).CurrentValue = sourceVersion;
        }
    }

    /// <summary>
    ///     Restores one entity staged for deletion earlier in the same write list to its tracked state.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="entity">The tracked entity found for the write key.</param>
    /// <returns><see langword="true" /> when the entity was staged for deletion and is tracked again.</returns>
    /// <remarks>
    ///     A later write for a key deleted earlier in the same write list must update the stored row. Adding a
    ///     second instance with the same key would fail tracking, and inserting it would collide with the row
    ///     the staged deletion has not removed yet, so the tracked entity returns to
    ///     <see cref="EntityState.Unchanged" /> and the caller copies the incoming values into it.
    /// </remarks>
    private static bool RestoreStagedDeletion<TContext, TReadModel>(TContext dbContext, TReadModel entity)
        where TContext : DbContext
        where TReadModel : class
    {
        var entry = dbContext.Entry(entity);

        if (entry.State != EntityState.Deleted)
        {
            return false;
        }

        entry.State = EntityState.Unchanged;
        return true;
    }

    /// <summary>
    ///     Loads one read-model row by its decomposed primary-key components.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="keyAccessors">The composite-key accessors for this composition.</param>
    /// <param name="key">The key of the row to load.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The tracked row, or <see langword="null" /> when absent.</returns>
    private static Task<TReadModel?> FindAsync<TContext, TReadModel, TKey>(TContext dbContext, ProjectionKeyAccessorRegistry keyAccessors,
        TKey key, CancellationToken cancellationToken)
        where TContext : DbContext
        where TReadModel : class
        where TKey : notnull
    {
        return dbContext.Set<TReadModel>()
            .FindAsync(keyAccessors.ToKeyValues<TReadModel, TKey>(dbContext, key), cancellationToken).AsTask();
    }
}
