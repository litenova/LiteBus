using System;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Outbox.DomainEvents;

/// <summary>
///     Tests whether a collected domain event type counts as subscribed through the message registry.
/// </summary>
/// <remarks>
///     <para>
///         Both the staging completion handler and the outbox composition validation read the subscription from the
///         same place: a main handler descriptor registered for the event type. Keeping the check in one type keeps
///         the run-time staging rule and the composition rule on the same definition of subscribed.
///     </para>
/// </remarks>
internal static class DomainEventSubscription
{
    /// <summary>
    ///     Tests whether the message registry holds a subscribed main handler for one domain event type.
    /// </summary>
    /// <param name="reader">The registry holding every registered message descriptor.</param>
    /// <param name="eventType">The runtime type of the drained domain event.</param>
    /// <returns><see langword="true" /> when a main handler subscribes directly or through a base type or interface; otherwise, <see langword="false" />.</returns>
    /// <remarks>
    ///     Projection handlers register as event handlers, so a projected event counts as subscribed without naming
    ///     projections here. Pre-stage, post, error, and completion handlers do not subscribe an event: only a main
    ///     handler delivers the staged event to a reaction.
    /// </remarks>
    internal static bool IsSubscribed(IMessageReader reader, Type eventType)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(eventType);

        var descriptor = reader.Find(eventType);

        return descriptor is not null && (descriptor.Handlers.Count > 0 || descriptor.IndirectHandlers.Count > 0);
    }
}
