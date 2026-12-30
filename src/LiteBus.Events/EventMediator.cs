using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Events.Abstractions;
using LiteBus.Events.MediationStrategies;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Events;

/// <summary>
///     Publishes events to their registered handlers through the mediation pipeline for immediate, in-process
///     broadcasting.
/// </summary>
/// <example>
///     Publish an order event to every registered handler:
///     <code><![CDATA[
///         await mediator.PublishAsync(new OrderPlacedEvent(orderId));
///     ]]></code>
/// </example>
public sealed class EventMediator : IEventMediator
{
    private readonly IMessageMediator _messageMediator;

    /// <summary>
    ///     Delegates event publication to the core message mediator.
    /// </summary>
    /// <param name="messageMediator">The core message mediator that runs the event pipeline.</param>
    /// <exception cref="ArgumentNullException"><paramref name="messageMediator" /> is <see langword="null" />.</exception>
    public EventMediator(IMessageMediator messageMediator)
    {
        ArgumentNullException.ThrowIfNull(messageMediator);

        _messageMediator = messageMediator;
    }

    /// <inheritdoc />
    public Task PublishAsync(IEvent @event, EventMediationSettings? eventMediationSettings = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        eventMediationSettings ??= new EventMediationSettings();

        var mediationStrategy = new AsyncBroadcastMediationStrategy<IEvent>(eventMediationSettings);
        var resolveStrategy = new ActualTypeOrFirstAssignableTypeMessageResolveStrategy();

        return _messageMediator.Mediate(@event, new MessageMediationRequest<IEvent, Task>
        {
            MessageMediationStrategy = mediationStrategy,
            MessageResolveStrategy = resolveStrategy,
            Tags = eventMediationSettings.Routing.Tags,
            Items = eventMediationSettings.Items,
            Identity = eventMediationSettings.Identity,
            Cause = eventMediationSettings.Cause,
            RegisterPlainMessagesOnSpot = eventMediationSettings.AutoRegisterUnregisteredMessageTypes,
            HandlerPredicate = handlerDescriptor => eventMediationSettings.Routing.HandlerPredicate(handlerDescriptor)
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task PublishAsync<TEvent>(TEvent @event, EventMediationSettings? eventMediationSettings = null, CancellationToken cancellationToken = default) where TEvent : notnull
    {
        ArgumentNullException.ThrowIfNull(@event);

        eventMediationSettings ??= new EventMediationSettings();

        var mediationStrategy = new AsyncBroadcastMediationStrategy<TEvent>(eventMediationSettings);
        var resolveStrategy = new ActualTypeOrFirstAssignableTypeMessageResolveStrategy();

        return _messageMediator.Mediate(@event, new MessageMediationRequest<TEvent, Task>
        {
            MessageMediationStrategy = mediationStrategy,
            MessageResolveStrategy = resolveStrategy,
            Tags = eventMediationSettings.Routing.Tags,
            Items = eventMediationSettings.Items,
            Identity = eventMediationSettings.Identity,
            Cause = eventMediationSettings.Cause,
            RegisterPlainMessagesOnSpot = eventMediationSettings.AutoRegisterUnregisteredMessageTypes,
            HandlerPredicate = handlerDescriptor => eventMediationSettings.Routing.HandlerPredicate(handlerDescriptor)
        }, cancellationToken);
    }
}
