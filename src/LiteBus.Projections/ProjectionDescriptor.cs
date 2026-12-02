using System;

namespace LiteBus.Projections;

/// <summary>
///     Describes one projection registration: the stable projection name, the read-model, key, event,
///     and projection implementation types, and whether the projection keeps state between events.
/// </summary>
public sealed record ProjectionDescriptor
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ProjectionDescriptor" /> class.
    /// </summary>
    /// <param name="projectionName">The stable projection name used for deduplication and diagnostics.</param>
    /// <param name="readModelType">The read-model document or row type.</param>
    /// <param name="keyType">The primary key type of the read model.</param>
    /// <param name="eventType">The event type projected by this registration.</param>
    /// <param name="projectionType">The projection implementation type.</param>
    /// <param name="isStateful">The value indicating whether the projection loads current state before applying an event.</param>
    public ProjectionDescriptor(
        string projectionName,
        Type readModelType,
        Type keyType,
        Type eventType,
        Type projectionType,
        bool isStateful)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);
        ArgumentNullException.ThrowIfNull(readModelType);
        ArgumentNullException.ThrowIfNull(keyType);
        ArgumentNullException.ThrowIfNull(eventType);
        ArgumentNullException.ThrowIfNull(projectionType);

        this.ProjectionName = projectionName;
        this.ReadModelType = readModelType;
        this.KeyType = keyType;
        this.EventType = eventType;
        this.ProjectionType = projectionType;
        this.IsStateful = isStateful;
    }

    /// <summary>
    ///     Gets the stable projection name used for deduplication and diagnostics.
    /// </summary>
    /// <value>The projection name stored in processed-event tracking.</value>
    public string ProjectionName { get; init; }

    /// <summary>
    ///     Gets the read-model document or row type.
    /// </summary>
    /// <value>The read-model type written by this projection.</value>
    public Type ReadModelType { get; init; }

    /// <summary>
    ///     Gets the primary key type of the read model.
    /// </summary>
    /// <value>The key type used to address read-model rows.</value>
    public Type KeyType { get; init; }

    /// <summary>
    ///     Gets the event type projected by this registration.
    /// </summary>
    /// <value>The event type consumed by the projection.</value>
    public Type EventType { get; init; }

    /// <summary>
    ///     Gets the projection implementation type.
    /// </summary>
    /// <value>The concrete projection type resolved from the container.</value>
    public Type ProjectionType { get; init; }

    /// <summary>
    ///     Gets a value indicating whether the projection loads current state before applying an event.
    /// </summary>
    /// <value><see langword="true" /> for stateful projections; otherwise, <see langword="false" />.</value>
    public bool IsStateful { get; init; }
}
