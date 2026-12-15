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
    /// <summary>
    ///     Shared in-process write gates keyed by normalized database path/key so concurrent writers in one process
    ///     do not spin on <c>SQLITE_BUSY</c>.
    /// </summary>
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> ProcessWriteGates = new(StringComparer.Ordinal);

    /// <summary>
    ///     The connection options supplied for this factory.
    /// </summary>
    private readonly SqliteConnectionOptions _options;

    /// <summary>
    ///     The optional caller-supplied connection that this factory borrows without disposing.
    /// </summary>
    private readonly SqliteConnection? _existingConnection;

    /// <summary>
    ///     The optional keep-alive anchor connection for shared in-memory databases (<c>Mode=Memory;Cache=Shared</c>)
    ///     or plain <c>:memory:</c> databases.
    /// </summary>
    private readonly SqliteConnection? _anchorConnection;

    /// <summary>
    ///     Indicates whether this factory reuses a single shared connection (for caller-supplied connections or
    ///     non-shared <c>:memory:</c> databases) that must not be disposed per operation.
    /// </summary>
    private readonly bool _reusesSingleConnection;

    /// <summary>
    ///     The normalized gate key for in-process write serialization.
    /// </summary>
    private readonly string _gateKey;

    /// <summary>
    ///     Serializes access when <see cref="_reusesSingleConnection" /> is <see langword="true" />.
    /// </summary>
    private readonly SemaphoreSlim _singleConnectionLock = new(1, 1);

    /// <summary>
    ///     Tracks whether this factory has been disposed.
    /// </summary>
    private bool _disposed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteConnectionFactory" /> class from a connection string.
    /// </summary>
    /// <param name="connectionString">The SQLite connection string.</param>
    /// <param name="pragmaOptions">Optional pragma and retry settings.</param>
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
    ///     Initializes a new instance of the <see cref="SqliteConnectionFactory" /> class from explicit options.
    /// </summary>
    /// <param name="options">The SQLite connection and pragma options.</param>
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
    ///     Gets the normalized database gate key used to match ambient SQLite transactions to this factory's database.
    /// </summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public string DatabaseKey => _gateKey;

    /// <summary>
    ///     Gets the pragma and concurrency retry options configured on this factory.
    /// </summary>
    public SqlitePragmaOptions PragmaOptions => _options.PragmaOptions;

    /// <summary>
    ///     Asynchronously acquires the shared per-database in-process write gate, or returns
    ///     <see langword="null" /> when <see cref="SqlitePragmaOptions.EnableInProcessWriteGate" /> is disabled.
    /// </summary>
    /// <param name="cancellationToken">A token used to cancel waiting on the write gate.</param>
    /// <returns>
    ///     A disposable lease that releases the write gate when disposed, or <see langword="null" /> when in-process
    ///     write gating is disabled.
    /// </returns>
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
    /// <param name="cancellationToken">A token used to cancel opening the connection.</param>
    /// <returns>An open connection lease.</returns>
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
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>The value returned by <paramref name="action" />.</returns>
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
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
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
    /// <param name="cancellationToken">A token used to cancel execution.</param>
    /// <returns>A task that completes once the pragmas are applied.</returns>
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

    /// <summary>
    ///     Ensures a shared connection is open and configured with the expected pragmas.
    /// </summary>
    /// <param name="connection">The shared connection.</param>
    /// <param name="pragmas">The pragma options to apply when opening.</param>
    private static void EnsureConnectionOpenAndConfigured(SqliteConnection connection, SqlitePragmaOptions pragmas)
    {
        if (connection.State != ConnectionState.Open)
        {
            connection.Open();
        }

        ApplyPragmas(connection, pragmas);
    }

    /// <summary>
    ///     Asynchronously ensures a shared connection is open and configured with the expected pragmas.
    /// </summary>
    /// <param name="connection">The shared connection.</param>
    /// <param name="pragmas">The pragma options to apply.</param>
    /// <param name="cancellationToken">A token used to cancel opening.</param>
    /// <returns>A task that completes when the connection is open and configured.</returns>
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

    /// <summary>
    ///     Builds the SQL batch that configures SQLite pragmas for an opened connection.
    /// </summary>
    /// <param name="pragmas">The pragma options.</param>
    /// <returns>The SQL pragma script.</returns>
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
        /// <summary>
        ///     The semaphore held until disposal.
        /// </summary>
        private SemaphoreSlim? _gate;

        /// <summary>
        ///     Initializes a new instance of the <see cref="WriteGateLease" /> class.
        /// </summary>
        /// <param name="gate">The acquired write-gate semaphore.</param>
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
