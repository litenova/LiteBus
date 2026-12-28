using System;
using System.Collections.Concurrent;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Storage.Sqlite.Exceptions;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Manages SQLite connections, per-connection pragmas, shared in-memory anchor lifetimes, and per-database
///     in-process write serialization.
/// </summary>
public sealed class SqliteConnectionFactory : IAsyncDisposable, IDisposable
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> ProcessWriteGates = new(StringComparer.Ordinal);

    private readonly SqliteConnectionOptions _options;

    private readonly SqliteConnection? _existingConnection;

    private readonly SqliteConnection? _anchorConnection;

    private readonly bool _reusesSingleConnection;

    private readonly string _gateKey;

    private readonly SemaphoreSlim _singleConnectionLock = new(1, 1);

    private bool _disposed;

    /// <summary>
    ///     Creates a factory that opens connections from a connection string.
    /// </summary>
    /// <param name="connectionString">Connection string for the database file or shared memory database.</param>
    /// <param name="pragmaOptions">Pragma and retry settings. <see langword="null" /> uses defaults.</param>
    /// <exception cref="SqliteStorageConfigurationException"><paramref name="connectionString" /> is null or whitespace.</exception>
    public SqliteConnectionFactory(string connectionString, SqlitePragmaOptions? pragmaOptions = null)
        : this(new SqliteConnectionOptions
        {
            ConnectionString = connectionString,
            PragmaOptions = pragmaOptions ?? new SqlitePragmaOptions()
        })
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
    }

    /// <summary>
    ///     Creates a factory from explicit connection or existing-connection options.
    /// </summary>
    /// <param name="options">Connection string or existing connection, plus pragma settings.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    /// <exception cref="SqliteStorageConfigurationException">Neither a connection string nor an existing connection was supplied.</exception>
    public SqliteConnectionFactory(SqliteConnectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;

        if (options.ExistingConnection is not null)
        {
            _existingConnection = options.ExistingConnection;
            _reusesSingleConnection = true;
            _gateKey = $"conn:{_existingConnection.GetHashCode()}";
            EnsureConnectionOpenAndConfigured(_existingConnection, options.PragmaOptions);
            return;
        }

        if (string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            throw new SqliteStorageConfigurationException(
                "A SQLite connection string or an existing SqliteConnection is required.");
        }

        var builder = new SqliteConnectionStringBuilder(options.ConnectionString);
        var dataSource = builder.DataSource ?? string.Empty;
        var isPlainInMemory = string.Equals(dataSource, ":memory:", StringComparison.OrdinalIgnoreCase)
            && builder.Cache != SqliteCacheMode.Shared;
        var isSharedInMemory = string.Equals(dataSource, ":memory:", StringComparison.OrdinalIgnoreCase)
            || builder.Mode == SqliteOpenMode.Memory;

        _gateKey = isPlainInMemory
            ? $"mem:{Guid.NewGuid():N}"
            : $"cs:{builder.ConnectionString}";

        if (isPlainInMemory)
        {
            _anchorConnection = new SqliteConnection(builder.ConnectionString);
            _anchorConnection.Open();
            ApplyPragmas(_anchorConnection, options.PragmaOptions);
            _reusesSingleConnection = true;
        }
        else if (isSharedInMemory)
        {
            _anchorConnection = new SqliteConnection(builder.ConnectionString);
            _anchorConnection.Open();
            ApplyPragmas(_anchorConnection, options.PragmaOptions);
            _reusesSingleConnection = false;
        }
        else
        {
            _reusesSingleConnection = false;
        }
    }

    /// <summary>
    ///     Normalized database key that matches ambient transactions to this factory's database.
    /// </summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public string DatabaseKey => _gateKey;

    /// <summary>
    ///     Pragma and concurrency retry options configured on this factory.
    /// </summary>
    public SqlitePragmaOptions PragmaOptions => _options.PragmaOptions;

    /// <summary>
    ///     Asynchronously acquires the shared per-database in-process write gate, or returns
    ///     <see langword="null" /> when <see cref="SqlitePragmaOptions.EnableInProcessWriteGate" /> is disabled.
    /// </summary>
    /// <param name="cancellationToken">Cancels waiting for the write gate before it is acquired.</param>
    /// <returns>
    ///     A disposable lease that releases the write gate when disposed, or <see langword="null" /> when in-process
    ///     write gating is disabled.
    /// </returns>
    /// <exception cref="ObjectDisposedException">This factory has been disposed.</exception>
    public async Task<IDisposable?> AcquireWriteGateAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_options.PragmaOptions.EnableInProcessWriteGate)
        {
            return null;
        }

        var writeGate = ProcessWriteGates.GetOrAdd(_gateKey, static _ => new SemaphoreSlim(1, 1));
        await writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new WriteGateLease(writeGate);
    }

    /// <summary>
    ///     Synchronously acquires the shared per-database in-process write gate, or returns
    ///     <see langword="null" /> when <see cref="SqlitePragmaOptions.EnableInProcessWriteGate" /> is disabled.
    /// </summary>
    /// <returns>
    ///     A disposable lease that releases the write gate when disposed, or <see langword="null" /> when in-process
    ///     write gating is disabled.
    /// </returns>
    /// <exception cref="ObjectDisposedException">This factory has been disposed.</exception>
    public IDisposable? AcquireWriteGate()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_options.PragmaOptions.EnableInProcessWriteGate)
        {
            return null;
        }

        var writeGate = ProcessWriteGates.GetOrAdd(_gateKey, static _ => new SemaphoreSlim(1, 1));
        writeGate.Wait();
        return new WriteGateLease(writeGate);
    }

    /// <summary>
    ///     Opens a configured <see cref="SqliteConnection" /> wrapped in a lease that disposes owned connections and
    ///     releases single-connection locks cleanly.
    /// </summary>
    /// <param name="cancellationToken">Cancels opening the connection before it completes.</param>
    /// <returns>An open connection lease.</returns>
    /// <exception cref="ObjectDisposedException">This factory has been disposed.</exception>
    public async Task<SqliteConnectionLease> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_reusesSingleConnection)
        {
            await _singleConnectionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var shared = _existingConnection ?? _anchorConnection
                    ?? throw new SqliteStorageConfigurationException("No active SQLite connection is available.");
                await EnsureConnectionOpenAndConfiguredAsync(shared, _options.PragmaOptions, cancellationToken)
                    .ConfigureAwait(false);
                return new SqliteConnectionLease(shared, ownsConnection: false, _singleConnectionLock);
            }
            catch
            {
                _singleConnectionLock.Release();
                throw;
            }
        }

        var connection = new SqliteConnection(_options.ConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await ApplyPragmasAsync(connection, _options.PragmaOptions, cancellationToken).ConfigureAwait(false);
            return new SqliteConnectionLease(connection, ownsConnection: true, lockToRelease: null);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    ///     Executes a write operation inside a <c>BEGIN IMMEDIATE</c> transaction with optional in-process write gating
    ///     and transient <c>SQLITE_BUSY</c> / <c>SQLITE_LOCKED</c> retries.
    /// </summary>
    /// <typeparam name="T">The result type returned by the write action.</typeparam>
    /// <param name="action">The transactional write action.</param>
    /// <param name="cancellationToken">Cancels the write before its transaction commits.</param>
    /// <returns>The value returned by <paramref name="action" />.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="action" /> is <see langword="null" />.</exception>
    /// <exception cref="ObjectDisposedException">This factory has been disposed.</exception>
    public async Task<T> ExecuteWriteAsync<T>(
        Func<SqliteConnection, SqliteTransaction, CancellationToken, Task<T>> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        ObjectDisposedException.ThrowIf(_disposed, this);

        SemaphoreSlim? writeGate = _options.PragmaOptions.EnableInProcessWriteGate
            ? ProcessWriteGates.GetOrAdd(_gateKey, static _ => new SemaphoreSlim(1, 1))
            : null;

        if (writeGate is not null)
        {
            await writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            return await SqliteRetryExecutor.ExecuteAsync(
                async ct =>
                {
                    var lease = await OpenConnectionAsync(ct).ConfigureAwait(false);
                    await using (lease.ConfigureAwait(false))
                    {
                        using var transaction = lease.Connection.BeginTransaction(IsolationLevel.Serializable, deferred: false);
                        var result = await action(lease.Connection, transaction, ct).ConfigureAwait(false);
                        await transaction.CommitAsync(ct).ConfigureAwait(false);
                        return result;
                    }
                },
                _options.PragmaOptions,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            writeGate?.Release();
        }
    }

    /// <summary>
    ///     Executes a non-returning write operation inside a <c>BEGIN IMMEDIATE</c> transaction with optional
    ///     in-process write gating and transient <c>SQLITE_BUSY</c> / <c>SQLITE_LOCKED</c> retries.
    /// </summary>
    /// <param name="action">The transactional write action.</param>
    /// <param name="cancellationToken">Cancels the write before its transaction commits.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="action" /> is <see langword="null" />.</exception>
    /// <exception cref="ObjectDisposedException">This factory has been disposed.</exception>
    public Task ExecuteWriteAsync(
        Func<SqliteConnection, SqliteTransaction, CancellationToken, Task> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        return ExecuteWriteAsync<int>(
            async (connection, transaction, ct) =>
            {
                await action(connection, transaction, ct).ConfigureAwait(false);
                return 0;
            },
            cancellationToken);
    }

    /// <summary>
    ///     Applies the configured SQLite pragmas to an open connection.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="pragmas">The pragma options to apply.</param>
    /// <exception cref="ArgumentNullException"><paramref name="connection" /> or <paramref name="pragmas" /> is <see langword="null" />.</exception>
    public static void ApplyPragmas(SqliteConnection connection, SqlitePragmaOptions pragmas)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pragmas);

        using var command = connection.CreateCommand();
        command.CommandText = BuildPragmaSql(pragmas);
        command.ExecuteNonQuery();
    }

    /// <summary>
    ///     Asynchronously applies the configured SQLite pragmas to an open connection.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="pragmas">The pragma options to apply.</param>
    /// <param name="cancellationToken">Cancels applying the pragmas before they complete.</param>
    /// <returns>A task that completes once the pragmas are applied.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection" /> or <paramref name="pragmas" /> is <see langword="null" />.</exception>
    public static async Task ApplyPragmasAsync(
        SqliteConnection connection,
        SqlitePragmaOptions pragmas,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pragmas);

        using var command = connection.CreateCommand();
        command.CommandText = BuildPragmaSql(pragmas);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_anchorConnection is not null)
        {
            await _anchorConnection.DisposeAsync().ConfigureAwait(false);
        }

        _singleConnectionLock.Dispose();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _anchorConnection?.Dispose();
        _singleConnectionLock.Dispose();
    }

    private static void EnsureConnectionOpenAndConfigured(SqliteConnection connection, SqlitePragmaOptions pragmas)
    {
        if (connection.State != ConnectionState.Open)
        {
            connection.Open();
        }

        ApplyPragmas(connection, pragmas);
    }

    private static async Task EnsureConnectionOpenAndConfiguredAsync(
        SqliteConnection connection,
        SqlitePragmaOptions pragmas,
        CancellationToken cancellationToken)
    {
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        await ApplyPragmasAsync(connection, pragmas, cancellationToken).ConfigureAwait(false);
    }

    private static string BuildPragmaSql(SqlitePragmaOptions pragmas)
    {
        var journal = pragmas.JournalMode switch
        {
            SqliteJournalMode.Wal => "WAL",
            SqliteJournalMode.Delete => "DELETE",
            SqliteJournalMode.Truncate => "TRUNCATE",
            SqliteJournalMode.Memory => "MEMORY",
            SqliteJournalMode.Persist => "PERSIST",
            SqliteJournalMode.Off => "OFF",
            _ => "WAL"
        };

        var synchronous = pragmas.SynchronousMode switch
        {
            SqliteSynchronousMode.Normal => "NORMAL",
            SqliteSynchronousMode.Full => "FULL",
            SqliteSynchronousMode.Extra => "EXTRA",
            SqliteSynchronousMode.Off => "OFF",
            _ => "NORMAL"
        };

        var busyTimeout = Math.Max(0, pragmas.BusyTimeoutMs);
        var foreignKeys = pragmas.ForeignKeys ? "ON" : "OFF";

        return $"PRAGMA journal_mode = {journal}; PRAGMA synchronous = {synchronous}; PRAGMA busy_timeout = {busyTimeout}; PRAGMA foreign_keys = {foreignKeys};";
    }

    /// <summary>
    ///     Releases the acquired per-database write gate once on disposal.
    /// </summary>
    private sealed class WriteGateLease : IDisposable
    {
        private SemaphoreSlim? _gate;

        /// <summary>
        ///     Creates a lease that releases <paramref name="gate" /> once on disposal.
        /// </summary>
        /// <param name="gate">Acquired write-gate semaphore to release.</param>
        public WriteGateLease(SemaphoreSlim gate)
        {
            _gate = gate;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            Interlocked.Exchange(ref _gate, null)?.Release();
        }
    }
}
