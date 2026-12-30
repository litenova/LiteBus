using System;
using System.Linq.Expressions;

namespace LiteBus.Projections.Abstractions;

/// <summary>
///     One atomic read-model write emitted by a stateless projection. The transaction runner
///     applies each write in list order inside the projection transaction.
/// </summary>
/// <remarks>
///     <see cref="Upsert" /> replaces unconditionally, <see cref="InsertIfAbsent" /> writes
///     only to a free key, <see cref="UpsertIfNewer" /> writes only when its source version is
///     strictly newer than the stored version, and <see cref="Delete" /> and
///     <see cref="DeleteWhere" /> remove rows.
/// </remarks>
/// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
/// <typeparam name="TKey">The primary key type of the read model.</typeparam>
public abstract record ProjectionWrite<TReadModel, TKey>
    where TReadModel : class
    where TKey : notnull
{
    private ProjectionWrite()
    {
    }

    /// <summary>
    ///     Inserts or unconditionally replaces the read model at <paramref name="Key" />.
    /// </summary>
    /// <param name="Key">The key of the row to upsert.</param>
    /// <param name="Value">The read-model value to store.</param>
    public sealed record Upsert(TKey Key, TReadModel Value) : ProjectionWrite<TReadModel, TKey>;

    /// <summary>
    ///     Inserts the read model at <paramref name="Key" /> only when no row exists at that key, so a redelivered event never overwrites a later state.
    /// </summary>
    /// <param name="Key">The key of the row to insert.</param>
    /// <param name="Value">The read-model value to store when the key is free.</param>
    public sealed record InsertIfAbsent(TKey Key, TReadModel Value) : ProjectionWrite<TReadModel, TKey>;

    /// <summary>
    ///     Inserts or replaces the read model at <paramref name="Key" /> only when <paramref name="SourceVersion" /> is strictly newer than the stored version.
    /// </summary>
    /// <param name="Key">The key of the row to conditionally upsert.</param>
    /// <param name="Value">The read-model value to store.</param>
    /// <param name="SourceVersion">The monotonic source version guarding against out-of-order regression.</param>
    public sealed record UpsertIfNewer(TKey Key, TReadModel Value, long SourceVersion) : ProjectionWrite<TReadModel, TKey>;

    /// <summary>
    ///     Deletes the read model at <paramref name="Key" /> when present.
    /// </summary>
    /// <param name="Key">The key of the row to delete.</param>
    public sealed record Delete(TKey Key) : ProjectionWrite<TReadModel, TKey>;

    /// <summary>
    ///     Deletes every read-model row matching <paramref name="Predicate" />.
    /// </summary>
    /// <param name="Predicate">The filter expression identifying rows to delete.</param>
    public sealed record DeleteWhere(Expression<Func<TReadModel, bool>> Predicate) : ProjectionWrite<TReadModel, TKey>;
}
