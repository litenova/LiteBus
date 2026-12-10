using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Projections.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Projections.Storage.EntityFrameworkCore;

/// <summary>
///     Stages the updated rows of one stateful projection attempt from a single batched key load.
/// </summary>
internal static class EfCoreStatefulWriteApplier
{
    /// <summary>
    ///     The maximum number of keys one batched key load query carries.
    /// </summary>
    /// <remarks>
    ///     Every key component becomes a query parameter, and SQL Server rejects a command with more than 2,100
    ///     parameters, so a large key list loads in chunks of this size instead of one unbounded filter.
    /// </remarks>
    private const int LoadBatchSize = 500;

    /// <summary>
    ///     Reloads every affected row with one query, then re-runs the pure apply for each requested key.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <typeparam name="TEvent">The source event type.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="keyAccessors">The composite-key accessors for this composition.</param>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="projection">The pure stateful projection instance.</param>
    /// <param name="message">The event to apply.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when every affected row is staged.</returns>
    internal static async Task ApplyAsync<TContext, TReadModel, TKey, TEvent>(TContext dbContext, ProjectionKeyAccessorRegistry keyAccessors,
        string projectionName, IStatefulProjection<TReadModel, TKey, TEvent> projection, TEvent message, CancellationToken cancellationToken)
        where TContext : DbContext
        where TReadModel : class
        where TKey : notnull
        where TEvent : notnull
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(keyAccessors);
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(message);

        var keys = projection.KeysFor(message);

        if (keys is null)
        {
            throw new InvalidOperationException(
                $"Projection '{projectionName}' returned a null key list for event '{message.GetType().FullName}'. Return an empty list when no rows are affected.");
        }

        if (keys.Count == 0)
        {
            return;
        }

        var rows = await LoadBatchAsync<TContext, TReadModel, TKey>(dbContext, keyAccessors, keys.Distinct().ToArray(), cancellationToken).ConfigureAwait(false);
        var currentByKey = new Dictionary<TKey, TReadModel?>();

        foreach (var distinctKey in keys.Distinct())
        {
            currentByKey[distinctKey] = FindMatch<TContext, TReadModel, TKey>(dbContext, keyAccessors, rows, distinctKey);
        }

        foreach (var key in keys)
        {
            ArgumentNullException.ThrowIfNull(key);

            var current = currentByKey[key];
            var next = projection.Apply(key, current, message);

            if (next is null)
            {
                if (current is not null)
                {
                    dbContext.Set<TReadModel>().Remove(current);
                    currentByKey[key] = null;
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
                // An earlier key in this event may have deleted the row only to re-add it here. The tracked
                // deleted entity then carries the stored row, so the incoming values update it instead of
                // inserting a second instance under the same key.
                var revived = RestoreStagedDeletion<TContext, TReadModel, TKey>(dbContext, keyAccessors, key, next);

                if (revived is not null)
                {
                    currentByKey[key] = revived;
                }
                else
                {
                    dbContext.Set<TReadModel>().Add(next);
                    currentByKey[key] = next;
                }
            }
            else
            {
                dbContext.Entry(current).CurrentValues.SetValues(next);
            }
        }
    }

    /// <summary>
    ///     Loads every requested row with one tracked query so retries observe current state.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="keyAccessors">The composite-key accessors for this composition.</param>
    /// <param name="keys">The distinct keys to load.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The tracked rows matching any requested key.</returns>
    private static async Task<IReadOnlyList<TReadModel>> LoadBatchAsync<TContext, TReadModel, TKey>(
        TContext dbContext, ProjectionKeyAccessorRegistry keyAccessors, TKey[] keys, CancellationToken cancellationToken)
        where TContext : DbContext
        where TReadModel : class
        where TKey : notnull
    {
        var propertyNames = ProjectionKeyAccessorRegistry.KeyPropertyNames<TReadModel>(dbContext);
        var rows = new List<TReadModel>();

        for (var start = 0; start < keys.Length; start += LoadBatchSize)
        {
            var chunk = keys.Skip(start).Take(LoadBatchSize).ToArray();
            var keyValues = chunk.Select(key => keyAccessors.ToKeyValues<TReadModel, TKey>(dbContext, key)).ToArray();
            var loaded = await dbContext.Set<TReadModel>().Where(BuildKeyFilter<TReadModel>(propertyNames, keyValues)).ToListAsync(cancellationToken).ConfigureAwait(false);
            rows.AddRange(loaded);
        }

        return rows;
    }

    /// <summary>
    ///     Builds one filter matching any of the requested key component tuples.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <param name="propertyNames">The primary-key property names in key order.</param>
    /// <param name="keyValues">The requested key component tuples in key order.</param>
    /// <returns>The filter matching rows whose key equals any requested tuple.</returns>
    private static Expression<Func<TReadModel, bool>> BuildKeyFilter<TReadModel>(
        IReadOnlyList<string> propertyNames, IReadOnlyList<object?[]> keyValues)
        where TReadModel : class
    {
        var parameter = Expression.Parameter(typeof(TReadModel), "row");
        Expression? body = null;

        foreach (var values in keyValues)
        {
            Expression? conjunction = null;

            for (var index = 0; index < propertyNames.Count; index++)
            {
                var property = Expression.Property(parameter, propertyNames[index]);
                Expression constant = values[index] is null
                    ? Expression.Constant(null, property.Type)
                    : Expression.Convert(Expression.Constant(values[index]), property.Type);
                conjunction = conjunction is null ? Expression.Equal(property, constant) : Expression.AndAlso(conjunction, Expression.Equal(property, constant));
            }

            body = body is null ? conjunction : Expression.OrElse(body!, conjunction!);
        }

        return Expression.Lambda<Func<TReadModel, bool>>(body!, parameter);
    }

    /// <summary>
    ///     Restores the tracked entity staged for deletion under one key and copies the incoming values into it.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="keyAccessors">The composite-key accessors for this composition.</param>
    /// <param name="key">The requested key whose staged deletion is restored.</param>
    /// <param name="next">The incoming row values to copy into the tracked entity.</param>
    /// <returns>The restored tracked entity, or <see langword="null" /> when no deletion is staged for the key.</returns>
    /// <remarks>
    ///     Adding a second instance under a key whose tracked entity is staged for deletion fails tracking, and
    ///     inserting it would collide with the stored row the staged deletion has not removed yet. Restoring the
    ///     tracked entity to <see cref="EntityState.Unchanged" /> and copying the incoming values makes the save
    ///     update that row instead.
    /// </remarks>
    private static TReadModel? RestoreStagedDeletion<TContext, TReadModel, TKey>(
        TContext dbContext, ProjectionKeyAccessorRegistry keyAccessors, TKey key, TReadModel next)
        where TContext : DbContext
        where TReadModel : class
        where TKey : notnull
    {
        var propertyNames = ProjectionKeyAccessorRegistry.KeyPropertyNames<TReadModel>(dbContext);
        var values = keyAccessors.ToKeyValues<TReadModel, TKey>(dbContext, key);

        foreach (var entry in dbContext.ChangeTracker.Entries<TReadModel>())
        {
            if (entry.State != EntityState.Deleted)
            {
                continue;
            }

            var matches = true;

            for (var index = 0; index < propertyNames.Count; index++)
            {
                if (!Equals(entry.Property(propertyNames[index]).CurrentValue, values[index]))
                {
                    matches = false;
                    break;
                }
            }

            if (!matches)
            {
                continue;
            }

            entry.State = EntityState.Unchanged;
            entry.CurrentValues.SetValues(next);
            return entry.Entity;
        }

        return null;
    }

    /// <summary>
    ///     Finds the loaded row whose primary-key components equal one requested key.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="keyAccessors">The composite-key accessors for this composition.</param>
    /// <param name="rows">The rows loaded by the batched query.</param>
    /// <param name="key">The requested key to match.</param>
    /// <returns>The matching row, or <see langword="null" /> when absent.</returns>
    private static TReadModel? FindMatch<TContext, TReadModel, TKey>(
        TContext dbContext, ProjectionKeyAccessorRegistry keyAccessors, IReadOnlyList<TReadModel> rows, TKey key)
        where TContext : DbContext
        where TReadModel : class
        where TKey : notnull
    {
        var propertyNames = ProjectionKeyAccessorRegistry.KeyPropertyNames<TReadModel>(dbContext);
        var values = keyAccessors.ToKeyValues<TReadModel, TKey>(dbContext, key);

        foreach (var row in rows)
        {
            var entry = dbContext.Entry(row);
            var matches = true;

            for (var index = 0; index < propertyNames.Count; index++)
            {
                if (!Equals(entry.Property(propertyNames[index]).CurrentValue, values[index]))
                {
                    matches = false;
                    break;
                }
            }

            if (matches)
            {
                return row;
            }
        }

        return null;
    }
}
