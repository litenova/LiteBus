using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace LiteBus.Commands.Storage.EntityFrameworkCore;

/// <summary>
///     Manages a scoped Entity Framework Core <see cref="DbContext" /> transaction as a command unit of work.
/// </summary>
/// <typeparam name="TContext">The application database context type.</typeparam>
/// <remarks>
///     <para>
///         Implements both <see cref="IUnitOfWork" /> and <see cref="IUnitOfWorkBoundary" />. When a command passes
///         guards, validators, and shortcuts, <see cref="BeginAsync" /> opens a relational transaction when one is not
///         already active on <typeparamref name="TContext" />. On success, <see cref="CommitAsync" /> calls
///         <see cref="DbContext.SaveChangesAsync(CancellationToken)" /> and commits the transaction it opened. On any
///         other ending, <see cref="RollbackAsync" /> rolls back that transaction and clears tracked changes.
///     </para>
///     <para>
///         For non-relational providers such as the EF Core in-memory provider, <see cref="BeginAsync" /> is a no-op,
///         <see cref="CommitAsync" /> saves tracked changes, and <see cref="RollbackAsync" /> clears the change tracker.
///     </para>
/// </remarks>
public sealed class EfCoreUnitOfWork<TContext> : IUnitOfWork, IUnitOfWorkBoundary, IAsyncDisposable, IDisposable
    where TContext : DbContext
{
    /// <summary>
    ///     The scoped database context committed or rolled back as the mediation ends.
    /// </summary>
    private readonly TContext _dbContext;

    /// <summary>
    ///     The database transaction opened by <see cref="BeginAsync" />, or <see langword="null" /> when no transaction
    ///     is owned by this unit of work.
    /// </summary>
    private IDbContextTransaction? _transaction;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreUnitOfWork{TContext}" /> class.
    /// </summary>
    /// <param name="dbContext">The scoped database context shared with handlers in the mediation scope.</param>
    public EfCoreUnitOfWork(TContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task BeginAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction is not null || !_dbContext.Database.IsRelational() || _dbContext.Database.CurrentTransaction is not null)
        {
            return;
        }

        _transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        if (_transaction is not null)
        {
            await _transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            await _transaction.DisposeAsync().ConfigureAwait(false);
            _transaction = null;
        }
    }

    /// <inheritdoc />
    public async Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction is not null)
        {
            try
            {
                await _transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await _transaction.DisposeAsync().ConfigureAwait(false);
                _transaction = null;
                _dbContext.ChangeTracker.Clear();
            }

            return;
        }

        _dbContext.ChangeTracker.Clear();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_transaction is not null)
        {
            await _transaction.DisposeAsync().ConfigureAwait(false);
            _transaction = null;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_transaction is not null)
        {
            _transaction.Dispose();
            _transaction = null;
        }
    }
}
