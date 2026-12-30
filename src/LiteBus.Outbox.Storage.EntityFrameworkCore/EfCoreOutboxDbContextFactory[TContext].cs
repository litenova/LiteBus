using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Outbox.Storage.EntityFrameworkCore;

/// <summary>
///     Adapts the Entity Framework context factory to the outbox operation-context contract.
/// </summary>
/// <typeparam name="TContext">The application database context type.</typeparam>
internal sealed class EfCoreOutboxDbContextFactory<TContext> : IEfCoreOutboxDbContextFactory
    where TContext : DbContext, IOutboxDbContext
{
    private readonly IDbContextFactory<TContext> _dbContextFactory;

    public EfCoreOutboxDbContextFactory(IDbContextFactory<TContext> dbContextFactory)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        _dbContextFactory = dbContextFactory;
    }

    /// <inheritdoc />
    public async ValueTask<IOutboxDbContext> CreateDbContextAsync(CancellationToken cancellationToken)
    {
        return await _dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
    }
}
