using Microsoft.EntityFrameworkCore;

namespace LiteBus.Projections.Storage.EntityFrameworkCore;

/// <summary>
///     Contract for an Entity Framework Core database context that exposes projection deduplication markers.
/// </summary>
public interface IProjectionDbContext
{
    /// <summary>
    ///     Gets the persisted projection processed-event rows.
    /// </summary>
    DbSet<ProjectionProcessedEventEntity> ProjectionProcessedEvents { get; }
}
