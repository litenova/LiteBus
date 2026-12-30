using System.Collections.Generic;

namespace LiteBus.Projections.Abstractions;

/// <summary>
///     Applies one event and its loaded context to read-model rows loaded by key.
///     Implementations are pure: they name the affected keys and compute the next row for
///     each key without performing I/O.
/// </summary>
/// <remarks>
///     The transaction runner loads the current row for each key from <see cref="KeysFor" />
///     and persists the result of <c>Apply</c> transactionally, once per event identifier.
///     Return <see langword="null" /> from <c>Apply</c> to delete the row.
/// </remarks>
/// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
/// <typeparam name="TKey">The primary key type of the read model.</typeparam>
/// <typeparam name="TEvent">The event type applied by this projection.</typeparam>
/// <typeparam name="TContext">The loaded context type supplied to the projection.</typeparam>
/// <example>
///     Accumulate paid amounts into an order summary row using the loaded pricing context:
///     <code>
///         public sealed class OrderPaidProjection : IEnrichedStatefulProjection&lt;OrderSummary, Guid, OrderPaid, OrderPricingContext&gt;
///         {
///             public IReadOnlyList&lt;Guid&gt; KeysFor(OrderPaid message, OrderPricingContext context) =&gt; [message.OrderId];
///             public OrderSummary? Apply(Guid key, OrderSummary? current, OrderPaid message, OrderPricingContext context)
///             {
///                 var start = current?.Amount ?? 0m;
///                 return new OrderSummary(key, start + message.Amount + context.TaxAmount);
///             }
///         }
///     </code>
/// </example>
public interface IEnrichedStatefulProjection<TReadModel, TKey, in TEvent, in TContext>
    where TReadModel : class
    where TKey : notnull
    where TEvent : notnull
{
    /// <summary>
    ///     Returns the keys of read-model rows affected by <paramref name="message" /> and <paramref name="context" />.
    /// </summary>
    /// <param name="message">The event to inspect.</param>
    /// <param name="context">The loaded context for the active mediation.</param>
    /// <returns>The distinct keys to load and update.</returns>
    IReadOnlyList<TKey> KeysFor(TEvent message, TContext context);

    /// <summary>
    ///     Computes the next read-model state for <paramref name="key" /> given its <paramref name="current" /> state, <paramref name="message" />, and <paramref name="context" />.
    /// </summary>
    /// <param name="key">The key being updated.</param>
    /// <param name="current">The current persisted read-model instance, or <see langword="null" /> when absent.</param>
    /// <param name="message">The event being applied.</param>
    /// <param name="context">The loaded context for the active mediation.</param>
    /// <returns>
    ///     The updated read-model instance to persist, or <see langword="null" /> to delete the row if it exists.
    /// </returns>
    TReadModel? Apply(TKey key, TReadModel? current, TEvent message, TContext context);
}
