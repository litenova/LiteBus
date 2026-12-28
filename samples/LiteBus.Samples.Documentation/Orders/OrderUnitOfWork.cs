using LiteBus.Messaging.Abstractions;

// <docs-snippet efcore-outbox-unit-of-work>
namespace LiteBus.Samples.Documentation.Orders;

/// <summary>
///     Commits the scoped order context after a successful mediation.
/// </summary>
public sealed class OrderUnitOfWork : IUnitOfWork
{
    private readonly OrdersDbContext _dbContext;

    public OrderUnitOfWork(OrdersDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task CommitAsync(CancellationToken cancellationToken)
    {
        return _dbContext.SaveChangesAsync(cancellationToken);
    }
}
// </docs-snippet>
