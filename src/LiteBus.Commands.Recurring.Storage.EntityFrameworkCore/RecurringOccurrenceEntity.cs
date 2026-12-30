using System;

namespace LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;

/// <summary>
///     Entity Framework Core persistence model for one recorded recurring loop occurrence.
/// </summary>
public sealed class RecurringOccurrenceEntity
{
    /// <summary>
    ///     Unique occurrence key that deduplicates scheduled executions across replicas.
    /// </summary>
    public string OccurrenceKey { get; set; } = string.Empty;

    /// <summary>
    ///     Recurring loop name that produced the occurrence.
    /// </summary>
    public string LoopName { get; set; } = string.Empty;

    /// <summary>
    ///     Tenant identifier for tenant-scoped occurrences; <see langword="null" /> when unscoped.
    /// </summary>
    public string? TenantId { get; set; }

    /// <summary>
    ///     Scheduled UTC instant of the occurrence.
    /// </summary>
    public DateTimeOffset ScheduledAt { get; set; }

    /// <summary>
    ///     UTC instant when the occurrence was recorded.
    /// </summary>
    public DateTimeOffset RecordedAt { get; set; }
}
