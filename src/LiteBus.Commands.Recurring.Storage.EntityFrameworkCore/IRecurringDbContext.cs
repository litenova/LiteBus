using Microsoft.EntityFrameworkCore;

namespace LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;

/// <summary>
///     Contract for an Entity Framework Core database context that exposes recurring lease and occurrence tables.
/// </summary>
public interface IRecurringDbContext
{
    /// <summary>
    ///     Gets the renewable single-flight lease rows.
    /// </summary>
    DbSet<RecurringLeaseEntity> RecurringLeases { get; }

    /// <summary>
    ///     Gets the recorded recurring occurrence rows.
    /// </summary>
    DbSet<RecurringOccurrenceEntity> RecurringOccurrences { get; }
}
