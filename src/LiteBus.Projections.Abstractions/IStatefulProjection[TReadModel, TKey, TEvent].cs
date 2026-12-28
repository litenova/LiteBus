using System.Collections.Generic;

namespace LiteBus.Projections.Abstractions;

/// <summary>
///     Applies one event to read-model rows loaded by key. Implementations are pure: they
///     name the affected keys and compute the next row for each key without performing I/O.
/// </summary>
/// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
/// <typeparam name="TKey">The primary key type of the read model.</typeparam>
/// <typeparam name="TEvent">The event type applied by this projection.</typeparam>
/// <remarks>
///     The transaction runner loads the current row for each key from <see cref="KeysFor" />
///     and passes it to <c>Apply</c>, then persists the result
///     transactionally, once per event identifier. Return <see langword="null" /> from
///     <c>Apply</c> to delete the row.
/// </remarks>
/// <example>
///     Accumulate paid amounts into an order summary row:
///     <code>
///         public sealed class OrderPaidProjection : IStatefulProjection&lt;OrderSummary, Guid, OrderPaid&gt;
///         {
///             public IReadOnlyList&lt;Guid&gt; KeysFor(OrderPaid message) =&gt; [message.OrderId];
///             public OrderSummary? Apply(Guid key, OrderSummary? current, OrderPaid message)
///             {
///                 var start = current?.Amount ?? 0m;
///                 return new OrderSummary(key, start + message.Amount);
///             }
///         }
///     </code>
/// </example>
public interface IStatefulProjection<TReadModel, TKey, in TEvent>
    where TReadModel : class
    where TKey : notnull
    where TEvent : notnull
{
    /// <summary>
    ///     Returns the keys of read-model rows affected by <paramref name="message" />.
    /// </summary>
    /// <param name="message">The event to inspect.</param>
    /// <returns>The distinct keys to load and update.</returns>
    IReadOnlyList<TKey> KeysFor(TEvent message);

    /// <summary>
    ///     Computes the next read-model state for <paramref name="key" /> given its <paramref name="current" /> state.
    /// </summary>
    /// <param name="key">The key being updated.</param>
    /// <param name="current">The current persisted read-model instance, or <see langword="null" /> when absent.</param>
    /// <param name="message">The event being applied.</param>
    /// <returns>
    ///     The updated read-model instance to persist, or <see langword="null" /> to delete the row if it exists.
    /// </returns>
    TReadModel? Apply(TKey key, TReadModel? current, TEvent message);
}
