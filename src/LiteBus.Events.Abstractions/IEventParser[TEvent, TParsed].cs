using LiteBus.Messaging.Abstractions;

namespace LiteBus.Events.Abstractions;

/// <summary>
///     Validates and parses an event into a strongly-typed representation during the Validation pre-stage.
/// </summary>
/// <typeparam name="TEvent">The event type.</typeparam>
/// <typeparam name="TParsed">The parsed event payload type.</typeparam>
public interface IEventParser<in TEvent, TParsed> : IMessageParser<TEvent, TParsed>
    where TEvent : IEvent
{
}
