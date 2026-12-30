using LiteBus.Messaging.Abstractions;

namespace LiteBus.Events.Abstractions;

/// <summary>
///     Runs after the handlers for events of type <typeparamref name="TEvent" /> have completed.
/// </summary>
/// <typeparam name="TEvent">The event type this post-handler runs for.</typeparam>
/// <remarks>
///     Runs on the success path, after every handler for <typeparamref name="TEvent" /> completes; it does not run
///     when the broadcast is denied, invalid, or faulted. Several post-handlers can be registered for the same event
///     type and all of them run in registration order. To observe denied or failed endings, use a completion handler.
/// </remarks>
public interface IEventPostHandler<in TEvent> : IMessagePostHandler<TEvent, object> where TEvent : notnull;
