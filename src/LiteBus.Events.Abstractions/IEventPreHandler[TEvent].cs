using LiteBus.Messaging.Abstractions;

namespace LiteBus.Events.Abstractions;

/// <summary>
///     Runs before the handlers for events of type <typeparamref name="TEvent" />.
/// </summary>
/// <typeparam name="TEvent">The event type this pre-handler runs for.</typeparam>
/// <remarks>
///     Runs after guards, validators, and shortcuts have allowed the event, and before the main handlers for
///     <typeparamref name="TEvent" />. It cannot stop the broadcast by returning; throwing faults the publication
///     and routes to error handlers. Several pre-handlers can be registered for the same event type and all of
///     them run in registration order.
/// </remarks>
public interface IEventPreHandler<in TEvent> : IMessagePreHandler<TEvent> where TEvent : notnull;
