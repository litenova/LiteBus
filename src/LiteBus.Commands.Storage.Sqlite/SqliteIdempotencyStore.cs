using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     SQLite-backed idempotency store that commits each claim and settlement on its own <c>BEGIN IMMEDIATE</c>
///     connection, separately from the application's unit of work.
/// </summary>
/// <remarks>
///     <para>
///         A claim inserts the key under <c>BEGIN IMMEDIATE</c> and lets the primary key refuse duplicates. An insert
///         that lands returns <see cref="IdempotencyClaim.Granted(string)" />. An insert refused by a completed row
///         returns <see cref="IdempotencyClaim.AlreadyCompleted(string?)" /> or
///         <see cref="IdempotencyClaim.FingerprintMismatch" /> when both stored and incoming fingerprints are set and
///         differ. An insert refused by an unsettled row within
///         <see cref="SqliteIdempotencyStoreOptions.ClaimTimeout" /> returns <see cref="IdempotencyClaim.InFlight" />;
///         older unsettled claims are taken over via compare-and-swap on <c>claimed_at</c>.
///     </para>
///     <para>
///         This store commits its own writes on its own connection from <see cref="SqliteConnectionFactory" />, so it
///         implements <see cref="ISeparatelyCommittedIdempotencyStore" /> and LiteBus settles its keys after the unit
///         of work commits. For atomic completion inside an active <see cref="SqliteUnitOfWork" /> transaction, enable
///         ambient transaction enlistment through
///         <see cref="SqliteIdempotencyModuleBuilder.EnableAmbientTransactionProvider(SqliteTransactionalWriteMode)" />,
///         which registers <see cref="SqliteTransactionalIdempotencyStore" /> instead.
///     </para>
/// </remarks>
public sealed class SqliteIdempotencyStore : ISeparatelyCommittedIdempotencyStore
{
    /// <summary>
    ///     The SQLite connection factory used to execute <c>BEGIN IMMEDIATE</c> claim and settlement transactions.
    /// </summary>
    private readonly SqliteConnectionFactory _connectionFactory;

    /// <summary>
    ///     The quoted idempotency keys table name built from options at construction time.
    /// </summary>
    private readonly string _tableName;

    /// <summary>
    ///     How long an unsettled claim blocks its key before a new caller takes it over.
    /// </summary>
    private readonly TimeSpan _claimTimeout;

    /// <summary>
    ///     The clock used to stamp claims and evaluate claim timeouts.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteIdempotencyStore" /> class.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The optional idempotency store options.</param>
    /// <param name="timeProvider">The optional clock used for claim timestamps and expiration.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="options" /> carries a non-positive claim timeout.</exception>
    public SqliteIdempotencyStore(
        SqliteConnectionFactory connectionFactory,
        SqliteIdempotencyStoreOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        options ??= new SqliteIdempotencyStoreOptions();
        options.Validate();

        _connectionFactory = connectionFactory;
        _tableName = SqliteIdentifier.Quote(options.TableName);
        _claimTimeout = options.ClaimTimeout;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public Task<IdempotencyClaim> TryClaimAsync(
        string key,
        string? fingerprint,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        return _connectionFactory.ExecuteWriteAsync(
            (connection, transaction, ct) => SqliteIdempotencyStoreCore.TryClaimAsync(
                connection,
                transaction,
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

        return _connectionFactory.ExecuteWriteAsync(
            (connection, transaction, ct) => SqliteIdempotencyStoreCore.CompleteAsync(
                connection,
                transaction,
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

        if (SqliteAmbientTransaction.Current is { } ambient)
        {
            ambient.OnAfterCompletion(ct => _connectionFactory.ExecuteWriteAsync(
                (connection, transaction, token) => SqliteIdempotencyStoreCore.ReleaseAsync(
                    connection,
                    transaction,
                    _tableName,
                    key,
                    claimToken,
                    token),
                ct));
            return Task.CompletedTask;
        }

        return _connectionFactory.ExecuteWriteAsync(
            (connection, transaction, ct) => SqliteIdempotencyStoreCore.ReleaseAsync(
                connection,
                transaction,
                _tableName,
                key,
                claimToken,
                ct),
            cancellationToken);
    }
}
