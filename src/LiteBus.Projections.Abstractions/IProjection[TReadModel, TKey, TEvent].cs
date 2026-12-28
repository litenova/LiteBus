using System.Collections.Generic;

namespace LiteBus.Projections.Abstractions;

/// <summary>
///     Projects one event to zero or more read-model writes. Implementations are pure: they
///     compute writes from the event and perform no I/O.
/// </summary>
/// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
/// <typeparam name="TKey">The primary key type of the read model.</typeparam>
/// <typeparam name="TEvent">The event type projected by this handler.</typeparam>
/// <remarks>
///     The transaction runner applies the returned writes in order, transactionally and once
///     per event identifier. Return an empty list when the event produces no writes.
/// </remarks>
/// <example>
///     Project a paid order into an order summary row:
///     <code>
///         public sealed class OrderPaidProjection : IProjection&lt;OrderSummary, Guid, OrderPaid&gt;
///         {
///             public IReadOnlyList&lt;ProjectionWrite&lt;OrderSummary, Guid&gt;&gt; Project(OrderPaid message) =&gt;
///                 [new ProjectionWrite&lt;OrderSummary, Guid&gt;.Upsert(message.OrderId,
///                     new OrderSummary(message.OrderId, message.Amount))];
///         }
///     </code>
/// </example>
public interface IProjection<TReadModel, TKey, in TEvent>
    where TReadModel : class
    where TKey : notnull
    where TEvent : notnull
{
    /// <summary>
    ///     Computes the read-model writes produced by <paramref name="message" /> without performing any I/O.
    /// </summary>
    /// <param name="message">The event to project.</param>
    /// <returns>The ordered read-model writes to apply transactionally.</returns>
    IReadOnlyList<ProjectionWrite<TReadModel, TKey>> Project(TEvent message);
}
