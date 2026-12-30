using LiteBus.Messaging.Abstractions;

namespace LiteBus.Events.Abstractions;

/// <summary>
///     Skips handler execution when an event of type <typeparamref name="TEvent" /> was already processed.
/// </summary>
/// <typeparam name="TEvent">The event type this shortcut runs for.</typeparam>
/// <remarks>
///     <typeparamref name="TEvent" /> is constrained to <see langword="notnull" /> rather than <see cref="IEvent" />,
///     so an event type without the LiteBus marker can use the full pipeline.
///     <para />
///     Return <see cref="Shortcut.Answer" /> when the event was already processed; the mediation reports
///     <see cref="MediationOutcome.Answered" /> and no handler runs. Shortcuts run after guards and validators, so a
///     denied or malformed event never reaches this stage.
/// </remarks>
public interface IEventShortcut<in TEvent> : IMessageShortcut<TEvent>
    where TEvent : notnull;
