using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Events.Abstractions;

/// <summary>
///     Broadcasts an event to every handler registered for its type.
/// </summary>
/// <remarks>
///     Each handler runs the full pipeline: guards, validators, shortcuts, pre-handlers, context loaders, the
///     handler, and post-handlers, with error handlers on faults and completion handlers on every ending.
///     Publishing completes successfully when no handler is registered, unless <see cref="EventMediationSettings.ThrowIfNoHandlerFound" />
///     is <see langword="true" />. A guard denial or validation failure reaches the publisher as an exception,
///     because an event produces no result for a refusal mapper to return.
/// </remarks>
/// <example>
///     Publish an order event to its handlers:
///     <code>
///         await eventMediator.PublishAsync(new OrderPlaced(orderId));
///     </code>
/// </example>
public interface IEventMediator
{
    /// <summary>
    ///     Publishes an event to all registered handlers for its type.
    /// </summary>
    /// <param name="event">The event instance to publish.</param>
    /// <param name="eventMediationSettings">
    ///     Optional settings for routing, handler filtering, and the no-handler behavior of this publication.
    /// </param>
    /// <param name="cancellationToken">Cancels publication before the handlers complete.</param>
    /// <returns>A task that completes when every handler and post-handler finishes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="event" /> is <see langword="null" />.</exception>
    /// <exception cref="LiteBusMessageDeniedException">A guard denied the event.</exception>
    /// <exception cref="LiteBusMessageInvalidException">A validator reported failures for the event.</exception>
    /// <exception cref="NoHandlerFoundException">
    ///     No handler is registered for the event and <see cref="EventMediationSettings.ThrowIfNoHandlerFound" /> is
    ///     <see langword="true" />.
    /// </exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    Task PublishAsync(IEvent @event, EventMediationSettings? eventMediationSettings = null, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Publishes a typed event to all registered handlers for its type.
    /// </summary>
    /// <typeparam name="TEvent">The event type to publish; it need not implement <see cref="IEvent" />.</typeparam>
    /// <param name="event">The event instance to publish.</param>
    /// <param name="eventMediationSettings">
    ///     Optional settings for routing, handler filtering, and the no-handler behavior of this publication.
    /// </param>
    /// <param name="cancellationToken">Cancels publication before the handlers complete.</param>
    /// <returns>A task that completes when every handler and post-handler finishes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="event" /> is <see langword="null" />.</exception>
    /// <exception cref="LiteBusMessageDeniedException">A guard denied the event.</exception>
    /// <exception cref="LiteBusMessageInvalidException">A validator reported failures for the event.</exception>
    /// <exception cref="NoHandlerFoundException">
    ///     No handler is registered for the event and <see cref="EventMediationSettings.ThrowIfNoHandlerFound" /> is
    ///     <see langword="true" />.
    /// </exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <remarks>
    ///     Use this overload for an event type that does not implement <see cref="IEvent" />.
    /// </remarks>
    Task PublishAsync<TEvent>(TEvent @event, EventMediationSettings? eventMediationSettings = null, CancellationToken cancellationToken = default)
        where TEvent : notnull;
}
