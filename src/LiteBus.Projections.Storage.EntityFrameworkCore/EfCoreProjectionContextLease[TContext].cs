using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Projections.Storage.EntityFrameworkCore;

/// <summary>
///     One projection attempt's database context and the scope that owns it when the host provides contexts per scope.
/// </summary>
/// <typeparam name="TContext">The application database context type.</typeparam>
internal sealed class EfCoreProjectionContextLease<TContext> : IAsyncDisposable
    where TContext : DbContext
{
    internal EfCoreProjectionContextLease(TContext context, IServiceScope? scope)
    {
        ArgumentNullException.ThrowIfNull(context);

        Context = context;
        Scope = scope;
    }

    internal TContext Context { get; }

    internal IServiceScope? Scope { get; }

    /// <summary>
    ///     Disposes the context, then the owning scope when one exists.
    /// </summary>
    /// <returns>A task that completes when disposal finishes.</returns>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await Context.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            Scope?.Dispose();
        }
    }

    internal static Func<CancellationToken, Task<EfCoreProjectionContextLease<TContext>>> FromFactory(
        IDbContextFactory<TContext> dbContextFactory)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);

        return async cancellationToken => new EfCoreProjectionContextLease<TContext>(
            await dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false), null);
    }

    internal static Func<CancellationToken, Task<EfCoreProjectionContextLease<TContext>>> FromScopeFactory(
        IServiceScopeFactory scopeFactory)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);

        return cancellationToken =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            var scope = scopeFactory.CreateScope();

            try
            {
                var dbContext = scope.ServiceProvider.GetService(typeof(TContext)) as TContext
                    ?? throw new LiteBusDependencyResolutionException(typeof(TContext));

                return Task.FromResult(new EfCoreProjectionContextLease<TContext>(dbContext, scope));
            }
            catch
            {
                // The scope owns nothing usable when resolution fails, so disposing it here keeps the failed
                // lease attempt from leaking the scope it already opened.
                scope.Dispose();
                throw;
            }
        };
    }

    internal static Func<CancellationToken, Task<EfCoreProjectionContextLease<TContext>>> FromDelegate(
        Func<CancellationToken, Task<TContext>> contextFactory)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);

        return async cancellationToken => new EfCoreProjectionContextLease<TContext>(
            await contextFactory(cancellationToken).ConfigureAwait(false), null);
    }
}
