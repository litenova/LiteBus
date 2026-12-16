using System;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Manages a scoped SQLite <c>BEGIN IMMEDIATE</c> transaction as both <see cref="IUnitOfWork" /> /
///     <see cref="IUnitOfWorkBoundary" /> and <see cref="ISqliteTransactionProvider" />.
/// </summary>
/// <remarks>
///     <para>
///         Starting the mediation transaction with <c>BEGIN IMMEDIATE</c> acquires the SQLite writer lock up front so
///         read-then-write command handlers never fail mid-flight with <c>SQLITE_BUSY_SNAPSHOT</c>.
///     </para>
///     <para>
///         LiteBus durable SQLite stores (<c>ISqliteTransactionProvider</c>) enlist automatically on the active
///         <see cref="Connection" /> and <see cref="Transaction" /> when <c>EnableAmbientTransactionProvider()</c> is
///         configured.
///     </para>
/// </remarks>
public sealed class SqliteUnitOfWork : IUnitOfWork, IUnitOfWorkBoundary, ISqliteTransactionProvider, IAsyncDisposable, IDisposable
{
    /// <summary>
    ///     The connection factory used to open a connection for the mediation scope.
    /// </summary>
    private readonly SqliteConnectionFactory _connectionFactory;

    /// <summary>
    ///     The optional DI scope services exposed to nested operations joining the ambient transaction.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    ///     The active per-database write gate lease held for the duration of the unit-of-work transaction.
    /// </summary>
    private IDisposable? _writeGate;

    /// <summary>
    ///     The active ambient SQLite transaction scope pushed for nested child scopes.
    /// </summary>
    private SqliteAmbientTransactionScope? _ambientScope;

    /// <summary>
    ///     The active connection lease opened by <see cref="BeginAsync" />.
    /// </summary>
    private SqliteConnectionLease? _lease;

    /// <summary>
    ///     The active <c>BEGIN IMMEDIATE</c> transaction opened by <see cref="BeginAsync" />.
    /// </summary>
    private SqliteTransaction? _transaction;

    /// <summary>
    ///     The outer ambient SQLite transaction scope joined by a nested unit-of-work scope, or <see langword="null" />
    ///     when this unit of work owns its own transaction.
    /// </summary>
    private SqliteAmbientTransactionScope? _joinedAmbientScope;

    /// <summary>
    ///     Tracks whether the transaction has already been committed or rolled back.
    /// </summary>
    private bool _completed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteUnitOfWork" /> class.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="serviceProvider">Optional DI scope services for the unit-of-work scope.</param>
    public SqliteUnitOfWork(SqliteConnectionFactory connectionFactory, IServiceProvider? serviceProvider = null)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        _connectionFactory = connectionFactory;
        _serviceProvider = serviceProvider;
    }

    /// <summary>
    ///     Gets the active SQLite connection when a unit-of-work transaction is open.
    /// </summary>
    public SqliteConnection? Connection => _joinedAmbientScope?.Connection ?? _lease?.Connection;

    /// <summary>
    ///     Gets the active SQLite transaction when a unit-of-work transaction is open.
    /// </summary>
    public SqliteTransaction? Transaction => _joinedAmbientScope?.Transaction ?? _transaction;

    /// <inheritdoc />
    public bool TryGetCurrent(
        [NotNullWhen(true)] out SqliteConnection? connection,
        [NotNullWhen(true)] out SqliteTransaction? transaction)
    {
        if (!_completed && _joinedAmbientScope is { IsActive: true } joined)
        {
            connection = joined.Connection;
            transaction = joined.Transaction;
            return true;
        }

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
        if (_transaction is not null || _joinedAmbientScope is not null)
        {
            return Task.CompletedTask;
        }

        if (SqliteAmbientTransaction.Current is { IsActive: true } activeAmbient
            && activeAmbient.MatchesDatabase(_connectionFactory.DatabaseKey))
        {
            _completed = false;
            _joinedAmbientScope = activeAmbient;
            return Task.CompletedTask;
        }

        SqliteAmbientTransaction.EnsureFlowSlot();
        return BeginCoreAsync(cancellationToken);
    }

    /// <summary>
    ///     Asynchronously acquires the SQLite write gate, opens the connection, starts <c>BEGIN IMMEDIATE</c>, and
    ///     publishes the ambient transaction scope.
    /// </summary>
    /// <param name="cancellationToken">A token used to cancel opening the unit-of-work transaction.</param>
    /// <returns>A task that completes when the transaction has begun.</returns>
    private async Task BeginCoreAsync(CancellationToken cancellationToken)
    {
        _completed = false;
        _writeGate = await _connectionFactory.AcquireWriteGateAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _lease = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            _transaction = await SqliteRetryExecutor.ExecuteAsync(
                _ => Task.FromResult(_lease.Connection.BeginTransaction(IsolationLevel.Serializable, deferred: false)),
                _connectionFactory.PragmaOptions,
                cancellationToken).ConfigureAwait(false);
            _ambientScope = SqliteAmbientTransaction.Push(
                _lease.Connection,
                _transaction,
                _serviceProvider,
                _connectionFactory.DatabaseKey);
        }
        catch
        {
            var scope = DetachAmbientScope();
            scope?.Dispose();
            await CleanupAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        if (_joinedAmbientScope is not null)
        {
            _completed = true;
            _joinedAmbientScope = null;
            return;
        }

        if (_transaction is null || _completed)
        {
            return;
        }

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
        if (_joinedAmbientScope is not null)
        {
            _completed = true;
            _joinedAmbientScope = null;
            return;
        }

        if (_transaction is null || _completed)
        {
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

    /// <summary>
    ///     Detaches and deactivates the active ambient transaction scope before releasing SQLite locks.
    /// </summary>
    /// <returns>The detached ambient transaction scope, or <see langword="null" /> when none was active.</returns>
    private SqliteAmbientTransactionScope? DetachAmbientScope()
    {
        var scope = _ambientScope;
        _ambientScope = null;
        scope?.Deactivate();
        return scope;
    }

    /// <summary>
    ///     Disposes the transaction, connection lease, and write gate held by this unit of work.
    /// </summary>
    /// <returns>A task that completes when cleanup finishes.</returns>
    private async Task CleanupAsync()
    {
        try
        {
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
