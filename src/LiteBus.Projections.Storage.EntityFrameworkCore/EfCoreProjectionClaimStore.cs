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
    /// <summary>
    ///     Stages the deduplication marker for one event in the current transaction.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="eventId">The unique event identifier used for deduplication.</param>
    /// <param name="clock">The clock used to stamp the processed-event marker.</param>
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

    /// <summary>
    ///     Checks whether one event was already claimed by one projection.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="eventId">The unique event identifier used for deduplication.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true" /> when the marker row exists; otherwise, <see langword="false" />.</returns>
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
