using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using Npgsql;

namespace LiteBus.Storage.PostgreSql.Holds;

/// <summary>
///     Acquires pipeline holds as PostgreSQL transaction-bound advisory locks on the ambient unit-of-work transaction.
/// </summary>
/// <remarks>
///     <see cref="HoldMode.Exclusive" /> keys run <c>pg_advisory_xact_lock</c> and <see cref="HoldMode.Shared" /> keys run
///     <c>pg_advisory_xact_lock_shared</c> on the connection and transaction exposed by
///     <see cref="IPostgreSqlTransactionProvider" />. PostgreSQL releases transaction-scoped locks atomically on
///     <c>COMMIT</c> or <c>ROLLBACK</c>, so the returned handle performs no unlock and every hold outlives the commit
///     boundary it protects. The provider works across replicas with no extra tables or connections.
/// </remarks>
public sealed class PostgreSqlHoldProvider : IHoldProvider
{
    /// <summary>
    ///     Supplies the ambient PostgreSQL connection and transaction owned by the current unit of work.
    /// </summary>
    private readonly IPostgreSqlTransactionProvider? _transactionProvider;

    /// <summary>
    ///     Executes one precomputed lock request instead of running Npgsql commands on the ambient transaction.
    /// </summary>
    private readonly Func<PostgreSqlHoldLockRequest, CancellationToken, Task>? _lockExecutor;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PostgreSqlHoldProvider" /> class.
    /// </summary>
    /// <param name="transactionProvider">The ambient transaction provider bound by the current unit of work.</param>
    public PostgreSqlHoldProvider(IPostgreSqlTransactionProvider? transactionProvider)
        : this(transactionProvider, null)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="PostgreSqlHoldProvider" /> class with a lock execution seam.
    /// </summary>
    /// <param name="transactionProvider">The ambient transaction provider bound by the current unit of work.</param>
    /// <param name="lockExecutor">Executes one lock request instead of running Npgsql commands on the ambient transaction.</param>
    internal PostgreSqlHoldProvider(
        IPostgreSqlTransactionProvider? transactionProvider,
        Func<PostgreSqlHoldLockRequest, CancellationToken, Task>? lockExecutor)
    {
        _transactionProvider = transactionProvider;
        _lockExecutor = lockExecutor;
    }

    /// <inheritdoc />
    public async Task<IAsyncDisposable> AcquireAsync(
        IReadOnlyList<HoldKey> orderedKeys,
        TimeSpan patience,
        string conflictRefusalCode,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(orderedKeys);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(patience, TimeSpan.Zero);
        ArgumentException.ThrowIfNullOrWhiteSpace(conflictRefusalCode);

        var sortedKeys = OrderHoldKeys(orderedKeys);

        if (sortedKeys.Count == 0)
        {
            return new PostgreSqlHoldRelease();
        }

        using var patienceSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patienceSource.CancelAfter(patience);
        var patienceToken = patienceSource.Token;

        Func<PostgreSqlHoldLockRequest, CancellationToken, Task> executeAsync;
        if (_lockExecutor is not null)
        {
            executeAsync = _lockExecutor;
        }
        else
        {
            if (_transactionProvider?.TryGetCurrent(out var connection, out var transaction) != true ||
                connection is null ||
                transaction is null)
            {
                throw new InvalidOperationException(
                    "PostgreSqlHoldProvider requires an active PostgreSQL transaction. " +
                    "Activate IPostgreSqlTransactionProvider in the current scope so holds run on the same transaction as the unit of work.");
            }

            executeAsync = (request, token) => ExecuteLockAsync(connection, transaction, request, token);
        }

        try
        {
            foreach (var key in sortedKeys)
            {
                await executeAsync(CreateLockRequest(key), patienceToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HoldConflictException(
                conflictRefusalCode,
                sortedKeys,
                $"Timed out after {patience} acquiring the PostgreSQL hold ({conflictRefusalCode}).");
        }

        return new PostgreSqlHoldRelease();
    }

    /// <summary>
    ///     Sorts hold keys ordinally by key with exclusive keys first and removes exact duplicates.
    /// </summary>
    /// <param name="keys">The hold keys declared for the mediated message.</param>
    /// <returns>The deduplicated keys in deadlock-free acquisition order.</returns>
    internal static IReadOnlyList<HoldKey> OrderHoldKeys(IReadOnlyList<HoldKey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);

        foreach (var key in keys)
        {
            ArgumentNullException.ThrowIfNull(key);
        }

        return keys
            .OrderBy(static key => key.Key, StringComparer.Ordinal)
            .ThenBy(static key => key.Mode == HoldMode.Exclusive ? 0 : 1)
            .Distinct()
            .ToArray();
    }

    /// <summary>
    ///     Builds the transaction-scoped advisory lock statement for a hold acquisition mode.
    /// </summary>
    /// <param name="mode">The acquisition mode of the hold key.</param>
    /// <returns>The advisory lock statement executed on the unit-of-work transaction.</returns>
    internal static string BuildLockCommandText(HoldMode mode)
    {
        return mode switch
        {
            HoldMode.Exclusive => "SELECT pg_advisory_xact_lock(@key1, @key2);",
            HoldMode.Shared => "SELECT pg_advisory_xact_lock_shared(@key1, @key2);",
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown hold mode."),
        };
    }

    /// <summary>
    ///     Creates the lock request for one hold key using the stable two-part advisory lock hashing.
    /// </summary>
    /// <param name="key">The hold key to acquire.</param>
    /// <returns>The lock request executed on the unit-of-work transaction.</returns>
    private static PostgreSqlHoldLockRequest CreateLockRequest(HoldKey key)
    {
        var (key1, key2) = PostgreSqlAdvisoryLockScope.CreateLockKeys(key.Key);
        return new PostgreSqlHoldLockRequest(key, key1, key2, BuildLockCommandText(key.Mode));
    }

    /// <summary>
    ///     Executes one advisory lock statement on the unit-of-work connection and transaction.
    /// </summary>
    /// <param name="connection">The open connection participating in the unit of work.</param>
    /// <param name="transaction">The transaction that contains the advisory lock.</param>
    /// <param name="request">The lock request to execute.</param>
    /// <param name="cancellationToken">A token that cancels the acquisition attempt.</param>
    /// <returns>A task that completes when PostgreSQL grants the lock.</returns>
    private static async Task ExecuteLockAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        PostgreSqlHoldLockRequest request,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = request.CommandText;
        command.Parameters.AddWithValue("key1", request.Key1);
        command.Parameters.AddWithValue("key2", request.Key2);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
