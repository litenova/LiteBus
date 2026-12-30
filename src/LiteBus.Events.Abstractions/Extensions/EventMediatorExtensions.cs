using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Events.Abstractions;

/// <summary>
///     Extension methods that publish events through <see cref="IEventMediator" />, with or without one routing tag.
/// </summary>
public static class EventMediatorExtensions
{
    /// <summary>
    ///     Publishes an event to every handler registered for its type.
    /// </summary>
    /// <param name="eventMediator">The mediator that publishes the event.</param>
    /// <param name="event">The event instance to publish.</param>
    /// <param name="cancellationToken">Cancels publication before the handlers complete.</param>
    /// <returns>A task that completes when every handler finishes.</returns>
    /// <exception cref="System.ArgumentNullException"><paramref name="event" /> is <see langword="null" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageDeniedException">A guard denied the event.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageInvalidException">A validator reported failures for the event.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.NoHandlerFoundException">
    ///     No handler is registered for the event and <see cref="EventMediationSettings.ThrowIfNoHandlerFound" /> is
    ///     <see langword="true" />.
    /// </exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <example>
    ///     Publish an event without settings:
    ///     <code>
    ///         await eventMediator.PublishAsync(new OrderPlaced(orderId), cancellationToken);
    ///     </code>
    /// </example>
    public static Task PublishAsync(this IEventMediator eventMediator, IEvent @event, CancellationToken cancellationToken = default)
    {
        return eventMediator.PublishAsync(@event, null, cancellationToken);
    }

    /// <summary>
    ///     Publishes an event to the handlers that carry <paramref name="tag" />.
    /// </summary>
    /// <param name="eventMediator">The mediator that publishes the event.</param>
    /// <param name="event">The event instance to publish.</param>
    /// <param name="tag">The routing tag for this publication; only handlers carrying the tag run.</param>
    /// <param name="cancellationToken">Cancels publication before the handlers complete.</param>
    /// <returns>A task that completes when every selected handler finishes.</returns>
    /// <exception cref="System.ArgumentNullException"><paramref name="event" /> is <see langword="null" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageDeniedException">A guard denied the event.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageInvalidException">A validator reported failures for the event.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.NoHandlerFoundException">
    ///     No handler carrying <paramref name="tag" /> is registered for the event and
    ///     <see cref="EventMediationSettings.ThrowIfNoHandlerFound" /> is <see langword="true" />.
    /// </exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <example>
    ///     Publish an event to handlers carrying one tag:
    ///     <code>
    ///         await eventMediator.PublishAsync(new OrderPlaced(orderId), "Billing", cancellationToken);
    ///     </code>
    /// </example>
    public static Task PublishAsync(this IEventMediator eventMediator, IEvent @event, string tag, CancellationToken cancellationToken = default)
    {
        return eventMediator.PublishAsync(@event,
            new EventMediationSettings
            {
                Routing = new EventRoutingSettings
                {
                    Tags = [tag]
                }
            },
            cancellationToken);
    }

    /// <summary>
    ///     Publishes a typed event to the handlers that carry <paramref name="tag" />.
    /// </summary>
    /// <typeparam name="TEvent">The event type to publish; it need not implement <see cref="IEvent" />.</typeparam>
    /// <param name="eventMediator">The mediator that publishes the event.</param>
    /// <param name="event">The event instance to publish.</param>
    /// <param name="tag">The routing tag for this publication; only handlers carrying the tag run.</param>
    /// <param name="cancellationToken">Cancels publication before the handlers complete.</param>
    /// <returns>A task that completes when every selected handler finishes.</returns>
    /// <exception cref="System.ArgumentNullException"><paramref name="event" /> is <see langword="null" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageDeniedException">A guard denied the event.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageInvalidException">A validator reported failures for the event.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.NoHandlerFoundException">
    ///     No handler carrying <paramref name="tag" /> is registered for the event and
    ///     <see cref="EventMediationSettings.ThrowIfNoHandlerFound" /> is <see langword="true" />.
    /// </exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <example>
    ///     Publish a typed event to handlers carrying one tag:
    ///     <code>
    ///         await eventMediator.PublishAsync&lt;OrderPlaced&gt;(new OrderPlaced(orderId), "Billing", cancellationToken);
    ///     </code>
    /// </example>
    public static Task PublishAsync<TEvent>(
        this IEventMediator eventMediator,
        TEvent @event,
        string tag,
        CancellationToken cancellationToken = default)
        where TEvent : notnull
    {
        return eventMediator.PublishAsync(@event,
            new EventMediationSettings
            {
                Routing = new EventRoutingSettings
                {
                    Tags = [tag]
                }
            },
            cancellationToken);
    }
}
