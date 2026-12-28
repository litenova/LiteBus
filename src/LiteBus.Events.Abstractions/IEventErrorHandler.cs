using LiteBus.Messaging.Abstractions;

namespace LiteBus.Events.Abstractions;

/// <summary>
///     Handles a fault raised while any event is being processed.
/// </summary>
/// <remarks>
///     Runs when a pre-handler, handler, or post-handler throws. Several error handlers can be registered for the
///     same event; each observes the fault through the mediation context.
/// </remarks>
public interface IEventErrorHandler : IMessageErrorHandler<IEvent, object>;
