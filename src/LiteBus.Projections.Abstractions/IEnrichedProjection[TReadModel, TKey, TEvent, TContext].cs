using System.Collections.Generic;

namespace LiteBus.Projections.Abstractions;

/// <summary>
///     Defines a pure stateless projection from an event and its loaded context to one or more read-model writes.
/// </summary>
/// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
/// <typeparam name="TKey">The primary key type of the read model.</typeparam>
/// <typeparam name="TEvent">The event type projected by this handler.</typeparam>
/// <typeparam name="TContext">The loaded context type supplied to the projection.</typeparam>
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
