using Microsoft.EntityFrameworkCore;

namespace LiteBus.Saga.Storage.EntityFrameworkCore;

/// <summary>
///     Contract for an Entity Framework Core database context that exposes durable saga state persistence.
/// </summary>
public interface ISagaDbContext
{
    /// <summary>
    ///     Gets the persisted saga state rows.
    /// </summary>
    DbSet<SagaStateEntity> SagaStates { get; }
}
