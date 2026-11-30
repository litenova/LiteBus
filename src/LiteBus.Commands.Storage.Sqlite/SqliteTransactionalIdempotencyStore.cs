using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Scoped SQLite idempotency store that writes onto the active <see cref="ISqliteTransactionProvider" />
///     transaction without implementing <see cref="ISeparatelyCommittedIdempotencyStore" />, so LiteBus settles claims
///     before unit-of-work commit inside the same transaction.
/// </summary>
public sealed class SqliteTransactionalIdempotencyStore : IIdempotencyStore
{
    /// <summary>
    ///     The optional SQLite connection factory used when <see cref="SqliteTransactionalWriteMode.AllowImmediateCommit" />
    ///     falls back to an auto-commit transaction.
    /// </summary>
    private readonly SqliteConnectionFactory? _connectionFactory;

    /// <summary>
    ///     The optional ambient SQLite transaction provider supplied by the current scope.
    /// </summary>
    private readonly ISqliteTransactionProvider? _transactionProvider;

    /// <summary>
    ///     The quoted idempotency keys table name built from options at construction time.
    /// </summary>
    private readonly string _tableName;

    /// <summary>
    ///     How long an unsettled claim blocks its key before a new caller takes it over.
    /// </summary>
    private readonly TimeSpan _claimTimeout;

    /// <summary>
    ///     Controls behavior when no ambient SQLite transaction is active.
    /// </summary>
    private readonly SqliteTransactionalWriteMode _writeMode;

    /// <summary>
    ///     The clock used to stamp claims and evaluate claim timeouts.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteTransactionalIdempotencyStore" /> class.
    /// </summary>
    /// <param name="connectionFactory">
    ///     The SQLite connection factory used for immediate-commit fallback, or <see langword="null" /> when
    ///     <see cref="SqliteTransactionalWriteMode.RequireActiveTransaction" /> is configured.
    /// </param>
    /// <param name="transactionProvider">The optional ambient SQLite transaction provider for the current scope.</param>
    /// <param name="options">The optional idempotency store options.</param>
    /// <param name="writeMode">Controls behavior when no ambient SQLite transaction is active.</param>
    /// <param name="timeProvider">The optional clock used for claim timestamps and expiration.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="connectionFactory" /> is <see langword="null" /> when
    ///     <paramref name="writeMode" /> is <see cref="SqliteTransactionalWriteMode.AllowImmediateCommit" />.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="options" /> carries a non-positive claim timeout.</exception>
    public SqliteTransactionalIdempotencyStore(
        SqliteConnectionFactory? connectionFactory,
        ISqliteTransactionProvider? transactionProvider,
        SqliteIdempotencyStoreOptions? options = null,
        SqliteTransactionalWriteMode writeMode = SqliteTransactionalWriteMode.RequireActiveTransaction,
        TimeProvider? timeProvider = null)
    {
        if (writeMode == SqliteTransactionalWriteMode.AllowImmediateCommit)
        {
            ArgumentNullException.ThrowIfNull(connectionFactory);
        }

        options ??= new SqliteIdempotencyStoreOptions();
        options.Validate();

        _connectionFactory = connectionFactory;
        _transactionProvider = transactionProvider;
        _tableName = SqliteIdentifier.Quote(options.TableName);
        _claimTimeout = options.ClaimTimeout;
        _writeMode = writeMode;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public Task<IdempotencyClaim> TryClaimAsync(
        string key,
        string? fingerprint,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        if (_transactionProvider?.TryGetCurrent(out var connection, out var transaction) == true)
        {
            return SqliteIdempotencyStoreCore.TryClaimAsync(
                connection,
                transaction,
                _tableName,
                _claimTimeout,
                _timeProvider,
                key,
                fingerprint,
                cancellationToken);
        }

        return RequireConnectionFactoryForFallback().ExecuteWriteAsync(
            (conn, tx, ct) => SqliteIdempotencyStoreCore.TryClaimAsync(
                conn,
                tx,
                _tableName,
                _claimTimeout,
                _timeProvider,
                key,
                fingerprint,
                ct),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task CompleteAsync(
        string key,
        string claimToken,
        string? payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(claimToken);

        if (_transactionProvider?.TryGetCurrent(out var connection, out var transaction) == true)
        {
            return SqliteIdempotencyStoreCore.CompleteAsync(
                connection,
                transaction,
                _tableName,
                _timeProvider,
                key,
                claimToken,
                payload,
                cancellationToken);
        }

        return RequireConnectionFactoryForFallback().ExecuteWriteAsync(
            (conn, tx, ct) => SqliteIdempotencyStoreCore.CompleteAsync(
                conn,
                tx,
                _tableName,
                _timeProvider,
                key,
                claimToken,
                payload,
                ct),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task ReleaseAsync(
        string key,
        string claimToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(claimToken);

        if (_transactionProvider?.TryGetCurrent(out var connection, out var transaction) == true)
        {
            if (_writeMode == SqliteTransactionalWriteMode.AllowImmediateCommit
                && _connectionFactory is not null
                && SqliteAmbientTransaction.Current is { } ambient)
            {
                ambient.OnAfterCompletion(ct => _connectionFactory.ExecuteWriteAsync(
                    (conn, tx, token) => SqliteIdempotencyStoreCore.ReleaseAsync(
                        conn,
                        tx,
                        _tableName,
                        key,
                        claimToken,
                        token),
                    ct));
                return Task.CompletedTask;
            }

            return SqliteIdempotencyStoreCore.ReleaseAsync(
                connection,
                transaction,
                _tableName,
                key,
                claimToken,
                cancellationToken);
        }

        if (_writeMode == SqliteTransactionalWriteMode.AllowImmediateCommit
            && _connectionFactory is not null
            && SqliteAmbientTransaction.Current is { } outerAmbient)
        {
            outerAmbient.OnAfterCompletion(ct => _connectionFactory.ExecuteWriteAsync(
                (conn, tx, token) => SqliteIdempotencyStoreCore.ReleaseAsync(
                    conn,
                    tx,
                    _tableName,
                    key,
                    claimToken,
                    token),
                ct));
            return Task.CompletedTask;
        }

        return RequireConnectionFactoryForFallback().ExecuteWriteAsync(
            (conn, tx, ct) => SqliteIdempotencyStoreCore.ReleaseAsync(
                conn,
                tx,
                _tableName,
                key,
                claimToken,
                ct),
            cancellationToken);
    }

    /// <summary>
    ///     Returns the connection factory when immediate-commit fallback is enabled, or throws when an active
    ///     ambient SQLite transaction is required.
    /// </summary>
    /// <returns>The SQLite connection factory for immediate-commit fallback.</returns>
    /// <exception cref="InvalidOperationException">
    ///     Thrown when <see cref="SqliteTransactionalWriteMode.RequireActiveTransaction" /> is active and no
    ///     <see cref="ISqliteTransactionProvider" /> transaction is open.
    /// </exception>
    private SqliteConnectionFactory RequireConnectionFactoryForFallback()
    {
        if (_writeMode == SqliteTransactionalWriteMode.AllowImmediateCommit && _connectionFactory is not null)
        {
            return _connectionFactory;
        }

        throw new InvalidOperationException(
            "SqliteTransactionalIdempotencyStore requires an active SQLite transaction. " +
            "Activate ISqliteTransactionProvider in the current scope (for example by calling BeginAsync on " +
            "SqliteUnitOfWork or running inside a command batch) or configure AllowImmediateCommit.");
    }
}
