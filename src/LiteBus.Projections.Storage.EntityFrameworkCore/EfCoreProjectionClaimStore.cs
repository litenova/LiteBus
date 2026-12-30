using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Projections.Storage.EntityFrameworkCore;

/// <summary>
///     Stages and checks projection deduplication markers inside the current projection attempt.
/// </summary>
internal static class EfCoreProjectionClaimStore
{
    internal static void Claim<TContext>(TContext dbContext, string projectionName, string eventId, TimeProvider clock)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(clock);

        dbContext.Set<ProjectionProcessedEventEntity>().Add(new ProjectionProcessedEventEntity
        {
            EventId = eventId,
            ProjectionName = projectionName,
            ProcessedAt = clock.GetUtcNow(),
        });
    }

    internal static Task<bool> IsAlreadyClaimedAsync<TContext>(
        TContext dbContext,
        string projectionName,
        string eventId,
        CancellationToken cancellationToken)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        return dbContext.Set<ProjectionProcessedEventEntity>().AsNoTracking()
            .AnyAsync(
                marker => marker.ProjectionName == projectionName && marker.EventId == eventId,
                cancellationToken);
    }
}
