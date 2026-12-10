using Microsoft.EntityFrameworkCore;

namespace LiteBus.Commands.Storage.EntityFrameworkCore;

/// <summary>
///     Contract for an Entity Framework Core database context that exposes command idempotency records.
/// </summary>
public interface IIdempotencyDbContext
{
    /// <summary>
    ///     Gets the persisted idempotency claim records.
    /// </summary>
    DbSet<IdempotencyRecordEntity> IdempotencyRecords { get; }
}
