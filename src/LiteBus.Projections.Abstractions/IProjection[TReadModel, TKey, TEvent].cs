using System.Collections.Generic;
using LiteBus.Events.Abstractions;

namespace LiteBus.Projections.Abstractions;

/// <summary>
///     Defines a pure stateless projection from an event to one or more read-model writes.
/// </summary>
/// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
/// <typeparam name="TKey">The primary key type of the read model.</typeparam>
/// <typeparam name="TEvent">The event type projected by this handler.</typeparam>
public interface IProjection<TReadModel, TKey, in TEvent>
    where TReadModel : class
    where TKey : notnull
    where TEvent : IEvent
{
    /// <summary>
    ///     Computes the read-model writes produced by <paramref name="message" /> without performing any I/O.
    /// </summary>
    /// <param name="message">The event to project.</param>
    /// <returns>The ordered read-model writes to apply transactionally.</returns>
    IReadOnlyList<ProjectionWrite<TReadModel, TKey>> Project(TEvent message);
}
