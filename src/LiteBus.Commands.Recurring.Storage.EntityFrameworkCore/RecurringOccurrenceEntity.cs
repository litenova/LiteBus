using System;

namespace LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;

/// <summary>
///     Entity Framework Core persistence model for one recorded recurring loop occurrence.
/// </summary>
public sealed class RecurringOccurrenceEntity
{
    /// <summary>
    ///     Gets or sets the unique occurrence key deduplicating scheduled executions across replicas.
    /// </summary>
    public string OccurrenceKey { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the recurring loop name.
    /// </summary>
    public string LoopName { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the optional tenant identifier for tenant-scoped occurrences.
    /// </summary>
    public string? TenantId { get; set; }

    /// <summary>
    ///     Gets or sets the scheduled UTC instant of the occurrence.
    /// </summary>
    public DateTimeOffset ScheduledAt { get; set; }

    /// <summary>
    ///     Gets or sets the UTC instant when the occurrence was recorded.
    /// </summary>
    public DateTimeOffset RecordedAt { get; set; }
}
