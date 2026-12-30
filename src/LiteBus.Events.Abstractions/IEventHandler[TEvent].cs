using LiteBus.Messaging.Abstractions;

namespace LiteBus.Events.Abstractions;

/// <summary>
///     Handles events of type <typeparamref name="TEvent" />.
/// </summary>
/// <typeparam name="TEvent">The event type this handler processes.</typeparam>
/// <remarks>
///     Several handlers can subscribe to the same event type; each runs independently, in priority order and then
///     registration order. Typical reactions update a projection, notify an external system, or start further work.
/// </remarks>
public interface IEventHandler<in TEvent> : IAsyncMessageHandler<TEvent> where TEvent : notnull;
