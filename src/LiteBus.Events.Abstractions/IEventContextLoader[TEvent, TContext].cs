using LiteBus.Messaging.Abstractions;

namespace LiteBus.Events.Abstractions;

/// <summary>
///     Loads the context an event handler needs after the validation and pre-handler stages.
/// </summary>
/// <typeparam name="TEvent">The event type.</typeparam>
/// <typeparam name="TContext">The loaded context type.</typeparam>
public interface IEventContextLoader<in TEvent, TContext> : IMessageContextLoader<TEvent, TContext>
    where TEvent : IEvent
{
}
