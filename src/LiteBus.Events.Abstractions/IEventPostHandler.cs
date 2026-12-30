using LiteBus.Messaging.Abstractions;

namespace LiteBus.Events.Abstractions;

/// <summary>
///     Runs after the handlers for an event have completed.
/// </summary>
/// <remarks>
///     Runs on the success path, after every handler for the event completes; it does not run when the broadcast is
///     denied, invalid, or faulted. Several post-handlers can be registered for the same event and all of them run.
///     Use it for logging, cleanup, or monitoring that must follow each handled event. To observe denied or failed
///     endings, use a completion handler.
/// </remarks>
public interface IEventPostHandler : IMessagePostHandler<IEvent, object>;
