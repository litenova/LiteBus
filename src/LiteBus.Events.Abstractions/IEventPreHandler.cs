using LiteBus.Messaging.Abstractions;

namespace LiteBus.Events.Abstractions;

/// <summary>
///     Runs before the handlers for an event.
/// </summary>
/// <remarks>
///     Runs after guards, validators, and shortcuts have allowed the event, and before the main handlers. It cannot
///     stop the broadcast by returning; throwing faults the publication and routes to error handlers. Use it for
///     enrichment, tracing, or opening a unit of work. Several pre-handlers can be registered and all of them run.
/// </remarks>
public interface IEventPreHandler : IMessagePreHandler<IEvent>;
