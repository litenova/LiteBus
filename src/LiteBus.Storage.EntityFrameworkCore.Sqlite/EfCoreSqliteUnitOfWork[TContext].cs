using System;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.EntityFrameworkCore;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace LiteBus.Storage.EntityFrameworkCore.Sqlite;

/// <summary>
///     Manages a scoped Entity Framework Core <see cref="DbContext" /> transaction on a shared SQLite connection as a
///     command unit of work with <c>BEGIN IMMEDIATE</c> semantics.
/// </summary>
/// <typeparam name="TContext">The application database context type.</typeparam>
/// <remarks>
///     <para>
///         Implements <see cref="IUnitOfWork" />, <see cref="IUnitOfWorkBoundary" />, and
///         <see cref="ISqliteTransactionProvider" />. When a command passes guards, validators, and shortcuts,
///         <see cref="BeginAsync" /> acquires the <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> write
///         gate, opens a connection, starts a <c>BEGIN IMMEDIATE</c> transaction, publishes a
///         <see cref="SqliteAmbientTransactionScope" /> for SQLite durable stores, and enlists
///         <typeparamref name="TContext" /> on the same connection and transaction through
///         <c>SetDbConnection</c> and <c>UseTransactionAsync</c>. On success, <see cref="CommitAsync" /> calls
///         <see cref="DbContext.SaveChangesAsync(CancellationToken)" /> and commits the shared transaction, so
///         Entity Framework Core writes and ambient SQLite outbox, audit, and idempotency writes commit atomically.
///         On any other ending, <see cref="RollbackAsync" /> rolls the shared transaction back and clears tracked
///         changes.
///     </para>
///     <para>
///         The database context must be configured with the SQLite provider and must not hold an open connection when
///         <see cref="BeginAsync" /> runs, because enlistment replaces its connection with the factory connection.
///         The busy-wait behavior while acquiring <c>BEGIN IMMEDIATE</c> comes from the configured
///         <see cref="SqlitePragmaOptions" /> busy timeout applied to every factory connection.
///     </para>
/// </remarks>
public sealed class EfCoreSqliteUnitOfWork<TContext> : IUnitOfWork, IUnitOfWorkBoundary, ISqliteTransactionProvider, IAsyncDisposable, IDisposable
    where TContext : DbContext
{
    private readonly TContext _dbContext;

    private readonly SqliteConnectionFactory _connectionFactory;

    private readonly IServiceProvider? _serviceProvider;

    private IDisposable? _writeGate;

    private SqliteAmbientTransactionScope? _ambientScope;

    private SqliteConnectionLease? _lease;

    private SqliteTransaction? _transaction;

    private IDbContextTransaction? _efTransaction;

    private bool _completed;

    /// <summary>
    ///     Creates a unit of work that enlists <paramref name="dbContext" /> on a shared SQLite transaction from
    ///     <paramref name="connectionFactory" />.
    /// </summary>
    /// <param name="dbContext">The scoped database context enlisted on the shared SQLite transaction.</param>
    /// <param name="connectionFactory">The SQLite connection factory supplying the shared connection.</param>
    /// <param name="serviceProvider">Optional DI scope services for the unit-of-work scope.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null" />.</exception>
    public EfCoreSqliteUnitOfWork(
        TContext dbContext,
        SqliteConnectionFactory connectionFactory,
        IServiceProvider? serviceProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(connectionFactory);
        _dbContext = dbContext;
        _connectionFactory = connectionFactory;
        _serviceProvider = serviceProvider;
    }

    /// <summary>
    ///     Active SQLite connection when a unit-of-work transaction is open.
    /// </summary>
    public SqliteConnection? Connection => _lease?.Connection;

    /// <summary>
    ///     Active SQLite transaction when a unit-of-work transaction is open.
    /// </summary>
    public SqliteTransaction? Transaction => _transaction;

    /// <inheritdoc />
    public bool TryGetCurrent(
        [NotNullWhen(true)] out SqliteConnection? connection,
        [NotNullWhen(true)] out SqliteTransaction? transaction)
    {
        if (!_completed && _lease is not null && _transaction is not null)
        {
            connection = _lease.Connection;
            transaction = _transaction;
            return true;
        }

        connection = null;
        transaction = null;
        return false;
    }

    /// <inheritdoc />
    public Task BeginAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction is not null || _dbContext.Database.CurrentTransaction is not null)
        {
            return Task.CompletedTask;
        }

        SqliteAmbientTransaction.EnsureFlowSlot();
        return BeginCoreAsync(cancellationToken);
    }

    private async Task BeginCoreAsync(CancellationToken cancellationToken)
    {
        if (!string.Equals(
                _dbContext.Database.ProviderName,
                EfCoreRelationalProviderNames.Sqlite,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"EfCoreSqliteUnitOfWork requires the SQLite provider '{EfCoreRelationalProviderNames.Sqlite}', " +
                $"but the database context is configured with '{_dbContext.Database.ProviderName ?? "<none>"}'.");
        }

        _completed = false;
        _writeGate = await _connectionFactory.AcquireWriteGateAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _lease = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            _transaction = _lease.Connection.BeginTransaction(IsolationLevel.Serializable, deferred: false);
            _ambientScope = SqliteAmbientTransaction.Push(
                _lease.Connection,
                _transaction,
                _serviceProvider,
                _connectionFactory.DatabaseKey);
            try
            {
                _dbContext.Database.SetDbConnection(_lease.Connection);
                _efTransaction = await _dbContext.Database
                    .UseTransactionAsync(_transaction, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch
            {
                var scope = DetachAmbientScope();
                scope?.Dispose();
                throw;
            }
        }
        catch
        {
            await CleanupAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction is null || _completed)
        {
            return;
        }

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await _transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        _completed = true;
        var scope = DetachAmbientScope();
        try
        {
            await CleanupAsync().ConfigureAwait(false);
            if (scope is not null)
            {
                await scope.RunDeferredAfterCompletionAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        finally
        {
            scope?.Dispose();
        }
    }

    /// <inheritdoc />
    public async Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction is null || _completed)
        {
            _dbContext.ChangeTracker.Clear();
            var idleScope = DetachAmbientScope();
            try
            {
                await CleanupAsync().ConfigureAwait(false);
                if (idleScope is not null)
                {
                    await idleScope.RunDeferredAfterCompletionAsync(CancellationToken.None).ConfigureAwait(false);
                }
            }
            finally
            {
                idleScope?.Dispose();
            }

            return;
        }

        SqliteAmbientTransactionScope? scope = null;
        try
        {
            await _transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _completed = true;
            _dbContext.ChangeTracker.Clear();
            scope = DetachAmbientScope();
            try
            {
                await CleanupAsync().ConfigureAwait(false);
                if (scope is not null)
                {
                    await scope.RunDeferredAfterCompletionAsync(CancellationToken.None).ConfigureAwait(false);
                }
            }
            finally
            {
                scope?.Dispose();
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        var scope = DetachAmbientScope();
        try
        {
            await CleanupAsync().ConfigureAwait(false);
            if (scope is not null)
            {
                await scope.RunDeferredAfterCompletionAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        finally
        {
            scope?.Dispose();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        var scope = DetachAmbientScope();
        if (_efTransaction is not null)
        {
            _efTransaction.Dispose();
            _efTransaction = null;
        }

        if (_transaction is not null)
        {
            _transaction.Dispose();
            _transaction = null;
        }

        if (_lease is not null)
        {
            _lease.Dispose();
            _lease = null;
        }

        _writeGate?.Dispose();
        _writeGate = null;

        if (scope is not null)
        {
            try
            {
                scope.RunDeferredAfterCompletionAsync(CancellationToken.None).GetAwaiter().GetResult();
            }
            finally
            {
                scope.Dispose();
            }
        }
    }

    private SqliteAmbientTransactionScope? DetachAmbientScope()
    {
        var scope = _ambientScope;
        _ambientScope = null;
        scope?.Deactivate();
        return scope;
    }

    private async Task CleanupAsync()
    {
        try
        {
            if (_efTransaction is not null)
            {
                await _efTransaction.DisposeAsync().ConfigureAwait(false);
                _efTransaction = null;
            }

            if (_transaction is not null)
            {
                await _transaction.DisposeAsync().ConfigureAwait(false);
                _transaction = null;
            }

            if (_lease is not null)
            {
                await _lease.DisposeAsync().ConfigureAwait(false);
                _lease = null;
            }
        }
        finally
        {
            _writeGate?.Dispose();
            _writeGate = null;
        }
    }
}
