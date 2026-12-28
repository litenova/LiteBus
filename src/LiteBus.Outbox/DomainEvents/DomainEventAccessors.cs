using System;
using System.Collections.Generic;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Outbox.DomainEvents;

/// <summary>
///     Harvests domain events from tracked aggregates into the mediation collector, using configured accessors with an
///     <see cref="IHasDomainEvents" /> fallback.
/// </summary>
/// <remarks>
///     <para>
///         Registered once as a singleton by the outbox module and read by every storage harvester, so configured
///         accessor pairs apply no matter which storage adapter tracks the aggregates.
///     </para>
///     <para>
///         A harvester clears the events it moved from each entity, so harvesting twice in one unit of work stages each
///         event once. Clearing also keeps nested mediations safe: a child mediation harvests and clears first, and the
///         parent finds nothing left to harvest.
///     </para>
/// </remarks>
public sealed class DomainEventAccessors
{
    private readonly DomainEventAccessor[] _accessors;

    /// <summary>
    ///     Creates <see cref="DomainEventAccessors" /> from the supplied accessor pairs.
    /// </summary>
    /// <param name="accessors">Configured accessor pairs.</param>
    /// <exception cref="ArgumentNullException"><paramref name="accessors" /> is <see langword="null" />.</exception>
    internal DomainEventAccessors(IReadOnlyList<DomainEventAccessor> accessors)
    {
        ArgumentNullException.ThrowIfNull(accessors);

        _accessors = [.. accessors];
    }

    /// <summary>
    ///     Moves the domain events of one tracked entity into the collector and clears them on the entity.
    /// </summary>
    /// <param name="entity">Tracked aggregate or document instance to harvest.</param>
    /// <param name="collector">Collector the outbox stages from.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="entity" /> or <paramref name="collector" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>
    ///     A configured accessor for the entity type wins; otherwise an entity implementing
    ///     <see cref="IHasDomainEvents" /> is harvested by default. Any other entity is ignored. Events are collected
    ///     before the entity is cleared, so a failure leaves the buffered events on the entity.
    /// </remarks>
    public void Harvest(object entity, IDomainEventCollector collector)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(collector);

        var accessor = FindAccessor(entity.GetType());

        if (accessor is not null)
        {
            HarvestWithAccessor(entity, accessor, collector);
            return;
        }

        if (entity is IHasDomainEvents buffered)
        {
            foreach (var domainEvent in buffered.DomainEvents)
            {
                collector.Collect(domainEvent);
            }

            buffered.ClearDomainEvents();
        }
    }

    private static void HarvestWithAccessor(object entity, DomainEventAccessor accessor, IDomainEventCollector collector)
    {
        foreach (var domainEvent in accessor.ReadEvents(entity))
        {
            collector.Collect(domainEvent);
        }

        accessor.ClearEvents(entity);
    }

    /// <summary>
    ///     Finds the configured accessor for one entity type.
    /// </summary>
    /// <param name="entityType">The runtime type of the tracked entity.</param>
    /// <returns>The matching accessor, or <see langword="null" /> when none matches.</returns>
    /// <remarks>
    ///     An exact type match wins first; otherwise the first registration in order whose test matches is used, so a
    ///     broad predicate registered before a specific type wins for the entities they both match. Register broad
    ///     conventions after the specific types they must not shadow.
    /// </remarks>
    private DomainEventAccessor? FindAccessor(Type entityType)
    {
        DomainEventAccessor? match = null;

        foreach (var candidate in _accessors)
        {
            if (candidate.AggregateType is not null && candidate.AggregateType == entityType)
            {
                return candidate;
            }

            if (match is null && candidate.IsMatch(entityType))
            {
                match = candidate;
            }
        }

        return match;
    }
}
