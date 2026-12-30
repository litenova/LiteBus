using System;

namespace LiteBus.Projections.Storage.EntityFrameworkCore;

/// <summary>
///     Entity Framework Core persistence model for one processed projection event marker.
/// </summary>
public sealed class ProjectionProcessedEventEntity
{
    /// <summary>
    ///     Unique event identifier that was projected. Part of the composite key with
    ///     <see cref="ProjectionName" />.
    /// </summary>
    public string EventId { get; set; } = string.Empty;

    /// <summary>
    ///     Stable projection name that projected the event. Part of the composite key with
    ///     <see cref="EventId" />.
    /// </summary>
    public string ProjectionName { get; set; } = string.Empty;

    /// <summary>
    ///     UTC timestamp when the projection claimed the event.
    /// </summary>
    public DateTimeOffset ProcessedAt { get; set; }
}
