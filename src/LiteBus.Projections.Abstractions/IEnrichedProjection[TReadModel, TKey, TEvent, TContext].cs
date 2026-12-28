using System.Collections.Generic;

namespace LiteBus.Projections.Abstractions;

/// <summary>
///     Projects one event and its loaded context to zero or more read-model writes.
///     Implementations are pure: they compute writes from the event and context and perform no I/O.
/// </summary>
/// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
/// <typeparam name="TKey">The primary key type of the read model.</typeparam>
/// <typeparam name="TEvent">The event type projected by this handler.</typeparam>
/// <typeparam name="TContext">The loaded context type supplied to the projection.</typeparam>
/// <remarks>
///     The transaction runner applies the returned writes in order, transactionally and once
///     per event identifier. Return an empty list when the event produces no writes.
/// </remarks>
/// <example>
///     Project a paid order with its loaded pricing context:
///     <code>
///         public sealed class OrderPaidProjection : IEnrichedProjection&lt;OrderSummary, Guid, OrderPaid, OrderPricingContext&gt;
///         {
///             public IReadOnlyList&lt;ProjectionWrite&lt;OrderSummary, Guid&gt;&gt; Project(OrderPaid message, OrderPricingContext context) =&gt;
///                 [new ProjectionWrite&lt;OrderSummary, Guid&gt;.Upsert(message.OrderId,
///                     new OrderSummary(message.OrderId, message.Amount + context.TaxAmount))];
///         }
///     </code>
/// </example>
public interface IEnrichedProjection<TReadModel, TKey, in TEvent, in TContext>
    where TReadModel : class
    where TKey : notnull
    where TEvent : notnull
{
    /// <summary>
    ///     Computes the read-model writes produced by <paramref name="message" /> and <paramref name="context" /> without performing any I/O.
    /// </summary>
    /// <param name="message">The event to project.</param>
    /// <param name="context">The loaded context for the active mediation.</param>
    /// <returns>The ordered read-model writes to apply transactionally.</returns>
    IReadOnlyList<ProjectionWrite<TReadModel, TKey>> Project(TEvent message, TContext context);
}
