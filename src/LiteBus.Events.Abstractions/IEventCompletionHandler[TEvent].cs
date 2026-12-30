using LiteBus.Messaging.Abstractions;

namespace LiteBus.Events.Abstractions;

/// <summary>
///     Runs when mediation of <typeparamref name="TEvent" /> ends, whatever the outcome.
/// </summary>
/// <typeparam name="TEvent">The event type this completion handler observes.</typeparam>
/// <remarks>
///     <typeparamref name="TEvent" /> is constrained to <see langword="notnull" /> rather than <see cref="IEvent" />,
///     so an event type without the LiteBus marker can use the full pipeline. The handler runs exactly once on
///     every path and cannot change the outcome.
/// </remarks>
public interface IEventCompletionHandler<TEvent> : IMessageCompletionHandler<TEvent>
    where TEvent : notnull;
