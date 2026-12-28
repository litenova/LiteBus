using LiteBus.Messaging.Abstractions;

namespace LiteBus.Events.Abstractions;

/// <summary>
///     Handles a fault raised while an event of type <typeparamref name="TEvent" /> is being processed.
/// </summary>
/// <typeparam name="TEvent">The event type whose faults this error handler observes.</typeparam>
/// <remarks>
///     Runs when a pre-handler, handler, or post-handler for <typeparamref name="TEvent" /> throws. Several error
///     handlers can be registered for the same event type; each observes the fault through the mediation context.
/// </remarks>
public interface IEventErrorHandler<TEvent> : IMessageErrorHandler<TEvent, object> where TEvent : notnull;
