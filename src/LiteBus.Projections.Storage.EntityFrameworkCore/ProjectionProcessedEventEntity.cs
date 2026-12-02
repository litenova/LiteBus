using System;

namespace LiteBus.Projections.Storage.EntityFrameworkCore;

/// <summary>
///     Entity Framework Core persistence model for one processed projection event marker.
/// </summary>
public sealed class ProjectionProcessedEventEntity
{
    /// <summary>
    ///     Gets or sets the unique event identifier that was projected.
    /// </summary>
    public string EventId { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the stable projection name that projected the event.
    /// </summary>
    public string ProjectionName { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the UTC timestamp when the event was claimed by the projection.
    /// </summary>
    public DateTimeOffset ProcessedAt { get; set; }
}
