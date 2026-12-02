using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Events.Abstractions;
using LiteBus.Projections.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Projections.Storage.EntityFrameworkCore;

/// <summary>
///     Stages the updated rows of one stateful projection attempt from a single batched key load.
/// </summary>
internal static class EfCoreStatefulWriteApplier
{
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
        where TEvent : IEvent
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
                dbContext.Set<TReadModel>().Add(next);
                currentByKey[key] = next;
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
        TContext dbContext, ProjectionKeyAccessorRegistry keyAccessors, IReadOnlyList<TKey> keys, CancellationToken cancellationToken)
        where TContext : DbContext
        where TReadModel : class
        where TKey : notnull
    {
        var propertyNames = ProjectionKeyAccessorRegistry.KeyPropertyNames<TReadModel>(dbContext);
        var keyValues = keys.Select(key => keyAccessors.ToKeyValues<TReadModel, TKey>(dbContext, key)).ToArray();

        return await dbContext.Set<TReadModel>().Where(BuildKeyFilter<TReadModel>(propertyNames, keyValues)).ToListAsync(cancellationToken).ConfigureAwait(false);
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
