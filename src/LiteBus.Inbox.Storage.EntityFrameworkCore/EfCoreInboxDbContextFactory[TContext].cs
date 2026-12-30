using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Inbox.Storage.EntityFrameworkCore;

/// <summary>
///     Adapts the Entity Framework context factory to the inbox operation-context contract.
/// </summary>
/// <typeparam name="TContext">The application database context type.</typeparam>
internal sealed class EfCoreInboxDbContextFactory<TContext> : IEfCoreInboxDbContextFactory
    where TContext : DbContext, IInboxDbContext
{
    private readonly IDbContextFactory<TContext> _dbContextFactory;

    public EfCoreInboxDbContextFactory(IDbContextFactory<TContext> dbContextFactory)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        _dbContextFactory = dbContextFactory;
    }

    /// <inheritdoc />
    public async ValueTask<IInboxDbContext> CreateDbContextAsync(CancellationToken cancellationToken)
    {
        return await _dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
    }
}
