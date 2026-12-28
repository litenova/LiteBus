using System;

namespace LiteBus.Projections;

/// <summary>
///     Describes one projection registration: the stable projection name, the read-model, key, event,
///     and projection implementation types, and whether the projection keeps state between events.
/// </summary>
public sealed record ProjectionDescriptor
{
    /// <summary>
    ///     Creates a descriptor for a plain projection, with no loaded context type.
    /// </summary>
    /// <param name="projectionName">The stable projection name used for deduplication and diagnostics.</param>
    /// <param name="readModelType">The read-model document or row type.</param>
    /// <param name="keyType">The primary key type of the read model.</param>
    /// <param name="eventType">The event type projected by this registration.</param>
    /// <param name="projectionType">The projection implementation type.</param>
    /// <param name="isStateful">Whether the projection loads current state before applying an event.</param>
    /// <param name="subscriberName">The stable subscriber name declared for the projection.</param>
    /// <param name="dispatchImmediately">Whether the projection type carries <see cref="LiteBus.Messaging.Abstractions.DispatchImmediatelyAttribute" />.</param>
    /// <param name="eventIdSelector">The optional selector that extracts the durable event identifier from an event, or <see langword="null" /> to read it from the execution context.</param>
    /// <exception cref="ArgumentException"><paramref name="projectionName" /> or <paramref name="subscriberName" /> is blank.</exception>
    /// <exception cref="ArgumentNullException">A type argument is <see langword="null" />.</exception>
    public ProjectionDescriptor(
        string projectionName,
        Type readModelType,
        Type keyType,
        Type eventType,
        Type projectionType,
        bool isStateful,
        string subscriberName,
        bool dispatchImmediately,
        Func<object, string>? eventIdSelector)
        : this(
            projectionName,
            readModelType,
            keyType,
            eventType,
            projectionType,
            isStateful,
            subscriberName,
            dispatchImmediately,
            eventIdSelector,
            contextType: null)
    {
    }

    /// <summary>
    ///     Creates a descriptor recording the projection name, read-model, key, event, and
    ///     implementation types, and whether the projection keeps state between events.
    /// </summary>
    /// <param name="projectionName">The stable projection name used for deduplication and diagnostics.</param>
    /// <param name="readModelType">The read-model document or row type.</param>
    /// <param name="keyType">The primary key type of the read model.</param>
    /// <param name="eventType">The event type projected by this registration.</param>
    /// <param name="projectionType">The projection implementation type.</param>
    /// <param name="isStateful">Whether the projection loads current state before applying an event.</param>
    /// <param name="subscriberName">The stable subscriber name declared for the projection.</param>
    /// <param name="dispatchImmediately">Whether the projection type carries <see cref="LiteBus.Messaging.Abstractions.DispatchImmediatelyAttribute" />.</param>
    /// <param name="eventIdSelector">The optional selector that extracts the durable event identifier from an event, or <see langword="null" /> to read it from the execution context.</param>
    /// <param name="contextType">The loaded context type supplied to an enriched projection, or <see langword="null" /> for a plain projection.</param>
    /// <exception cref="ArgumentException"><paramref name="projectionName" /> or <paramref name="subscriberName" /> is blank.</exception>
    /// <exception cref="ArgumentNullException">A type argument is <see langword="null" />.</exception>
    public ProjectionDescriptor(
        string projectionName,
        Type readModelType,
        Type keyType,
        Type eventType,
        Type projectionType,
        bool isStateful,
        string subscriberName,
        bool dispatchImmediately,
        Func<object, string>? eventIdSelector,
        Type? contextType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);
        ArgumentNullException.ThrowIfNull(readModelType);
        ArgumentNullException.ThrowIfNull(keyType);
        ArgumentNullException.ThrowIfNull(eventType);
        ArgumentNullException.ThrowIfNull(projectionType);
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriberName);

        ProjectionName = projectionName;
        ReadModelType = readModelType;
        KeyType = keyType;
        EventType = eventType;
        ProjectionType = projectionType;
        IsStateful = isStateful;
        SubscriberName = subscriberName;
        DispatchImmediately = dispatchImmediately;
        EventIdSelector = eventIdSelector;
        ContextType = contextType;
    }

    /// <summary>
    ///     Stable projection name used for deduplication and diagnostics.
    /// </summary>
    /// <value>The projection name stored in processed-event tracking.</value>
    public string ProjectionName { get; init; }

    /// <summary>
    ///     Read-model document or row type.
    /// </summary>
    /// <value>The read-model type written by this projection.</value>
    public Type ReadModelType { get; init; }

    /// <summary>
    ///     Primary key type of the read model.
    /// </summary>
    /// <value>The key type used to address read-model rows.</value>
    public Type KeyType { get; init; }

    /// <summary>
    ///     Event type projected by this registration.
    /// </summary>
    /// <value>The event type consumed by the projection.</value>
    public Type EventType { get; init; }

    /// <summary>
    ///     Projection implementation type.
    /// </summary>
    /// <value>The concrete projection type resolved from the container.</value>
    public Type ProjectionType { get; init; }

    /// <summary>
    ///     Whether the projection loads current state before applying an event.
    /// </summary>
    /// <value><see langword="true" /> for stateful projections; otherwise, <see langword="false" />.</value>
    public bool IsStateful { get; init; }

    /// <summary>
    ///     Stable subscriber name declared for this projection.
    /// </summary>
    /// <value>The name from <see cref="LiteBus.Messaging.Abstractions.SubscriberNameAttribute" /> on the projection type, or the registration name when the projection carries none.</value>
    /// <remarks>
    ///     The projection module registers the handler adapter with this name, so per-handler outbox
    ///     envelopes record it and dispatch matches them by it.
    /// </remarks>
    public string SubscriberName { get; init; }

    /// <summary>
    ///     Whether the projection type carries <see cref="LiteBus.Messaging.Abstractions.DispatchImmediatelyAttribute" />.
    /// </summary>
    /// <value><see langword="true" /> when the projection type carries <see cref="LiteBus.Messaging.Abstractions.DispatchImmediatelyAttribute" />; otherwise, <see langword="false" />.</value>
    public bool DispatchImmediately { get; init; }

    /// <summary>
    ///     Optional selector that extracts the durable event identifier from an event.
    /// </summary>
    /// <value>
    ///     The selector invoked with the event instance, or <see langword="null" /> when the handler reads the
    ///     identifier from the execution context. Stored untyped because the descriptor is not generic; the handler
    ///     invokes it only with the registered event type, so the cast cannot fail.
    /// </value>
    public Func<object, string>? EventIdSelector { get; init; }

    /// <summary>
    ///     Loaded context type supplied to an enriched projection, or <see langword="null" /> for a plain projection.
    /// </summary>
    /// <value>The context type loaded via <see cref="LiteBus.Messaging.Abstractions.IMessageContext{TContext}" />, or <see langword="null" />.</value>
    public Type? ContextType { get; init; }
}
