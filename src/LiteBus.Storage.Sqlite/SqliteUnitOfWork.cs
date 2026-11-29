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
    ///     The active connection lease opened by <see cref="BeginAsync" />.
    /// </summary>
    private SqliteConnectionLease? _lease;

    /// <summary>
    ///     The active <c>BEGIN IMMEDIATE</c> transaction opened by <see cref="BeginAsync" />.
    /// </summary>
    private SqliteTransaction? _transaction;

    /// <summary>
    ///     Tracks whether the transaction has already been committed or rolled back.
    /// </summary>
    private bool _completed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteUnitOfWork" /> class.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    public SqliteUnitOfWork(SqliteConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        _connectionFactory = connectionFactory;
    }

    /// <summary>
    ///     Gets the active SQLite connection when a unit-of-work transaction is open.
    /// </summary>
    public SqliteConnection? Connection => _lease?.Connection;

    /// <summary>
    ///     Gets the active SQLite transaction when a unit-of-work transaction is open.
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
    public async Task BeginAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction is not null)
        {
            return;
        }

        _completed = false;
        _lease = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            _transaction = await SqliteRetryExecutor.ExecuteAsync(
                _ => Task.FromResult(_lease.Connection.BeginTransaction(IsolationLevel.Serializable, deferred: false)),
                _connectionFactory.PragmaOptions,
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await _lease.DisposeAsync().ConfigureAwait(false);
            _lease = null;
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

        await _transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        _completed = true;
        await CleanupAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction is null || _completed)
        {
            await CleanupAsync().ConfigureAwait(false);
            return;
        }

        try
        {
            await _transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _completed = true;
            await CleanupAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        return new ValueTask(CleanupAsync());
    }

    /// <inheritdoc />
    public void Dispose()
    {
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
    }

    /// <summary>
    ///     Disposes the transaction and connection lease held by this unit of work.
    /// </summary>
    /// <returns>A task that completes when cleanup finishes.</returns>
    private async Task CleanupAsync()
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
}
