using LiteBus.Messaging.Abstractions;

namespace LiteBus.Events.Abstractions;

/// <summary>
///     Decides whether an event of type <typeparamref name="TEvent" /> may reach its handlers.
/// </summary>
/// <typeparam name="TEvent">The event type this guard runs for.</typeparam>
/// <remarks>
///     <typeparamref name="TEvent" /> is constrained to <see langword="notnull" /> rather than <see cref="IEvent" />,
///     so an event type without the LiteBus marker can use the full pipeline.
///     <para />
///     Denial stops the broadcast before any handler runs and reaches the publisher as
///     <see cref="LiteBusMessageDeniedException" />. To skip reactions to an event already processed, use
///     <see cref="IEventShortcut{TEvent}" />; to select handlers instead of stopping the broadcast, use
///     <see cref="EventHandlerFilter" />.
/// </remarks>
public interface IEventGuard<in TEvent> : IMessageGuard<TEvent>
    where TEvent : notnull;
