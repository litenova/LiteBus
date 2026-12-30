using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Storage.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Acquires recurring command single-flight leases as renewable rows in a SQLite table under <c>BEGIN IMMEDIATE</c>.
/// </summary>
/// <remarks>
///     <para>
///         Each acquisition executes an upsert against <c>litebus_recurring_leases</c>: the row is inserted when absent,
///         or taken over when its <c>expires_at</c> UTC ticks have lapsed. The statement returns a row only to the
///         winner, so a second holder racing the same name receives <see langword="null" />.
///     </para>
///     <para>
///         The returned handle renews the row in the background while held and deletes it on dispose when this holder
///         still owns it. A renewal that finds the lease taken or fails cancels
///         <see cref="IRecurringCommandLeaseHandle.LeaseLost" />, whereas a graceful <see cref="LeaseHandle.DisposeAsync" />
///         never cancels it.
///     </para>
/// </remarks>
public sealed class SqliteRecurringCommandLease : IRecurringCommandLease, IAsyncDisposable
{
    private readonly SqliteConnectionFactory _connectionFactory;

    private readonly string _tableName;

    private readonly TimeSpan _leaseDuration;

    private readonly TimeSpan _renewInterval;

    private readonly ILogger<SqliteRecurringCommandLease> _logger;

    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Creates a lease whose table, lease duration, and renewal interval come from the options.
    /// </summary>
    /// <param name="connectionFactory">The factory that opens SQLite writes under <c>BEGIN IMMEDIATE</c>.</param>
    /// <param name="options">The lease table, schema bootstrap, and timing options, or <see langword="null" /> for defaults.</param>
    /// <param name="logger">Records renewal failures and stolen leases, or <see langword="null" /> to discard them.</param>
    /// <param name="timeProvider">The optional clock used for UTC tick timestamps and renewal delays.</param>
    /// <exception cref="ArgumentNullException"><paramref name="connectionFactory" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">A table name in <paramref name="options" /> is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     The configured lease duration or effective renewal interval is zero or negative.
    /// </exception>
    public SqliteRecurringCommandLease(
        SqliteConnectionFactory connectionFactory,
        SqliteRecurringLeaseOptions? options = null,
        ILogger<SqliteRecurringCommandLease>? logger = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        options ??= new SqliteRecurringLeaseOptions();
        options.Validate();

        _connectionFactory = connectionFactory;
        _tableName = SqliteIdentifier.Quote(options.TableName);
        _leaseDuration = options.LeaseDuration;
        _renewInterval = options.EffectiveRenewInterval;
        _logger = logger ?? NullLogger<SqliteRecurringCommandLease>.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<IRecurringCommandLeaseHandle?> TryAcquireAsync(string leaseName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leaseName);

        // A fresh holder identity per acquisition, so disposing an expired handle from this instance can
        // never match and delete the row of a later handle that re-acquired the same lease name.
        var holder = CreateHolderIdentity();

        var sql = $"""
                   INSERT INTO {_tableName} (lease_name, holder, acquired_at, expires_at, renewed_at)
                   VALUES (@leaseName, @holder, @now, @expiresAt, @now)
                   ON CONFLICT (lease_name) DO UPDATE
                   SET holder = excluded.holder,
                       acquired_at = excluded.acquired_at,
                       expires_at = excluded.expires_at,
                       renewed_at = excluded.renewed_at
                   WHERE {_tableName}.expires_at <= @now
                   RETURNING lease_name;
                   """;

        var winner = await _connectionFactory.ExecuteWriteAsync(
            async (connection, transaction, ct) =>
            {
                var now = _timeProvider.GetUtcNow();
                var nowTicks = SqliteValueEncoding.ToUtcTicks(now);
                var expiresAtTicks = SqliteValueEncoding.ToUtcTicks(now + _leaseDuration);

                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = sql;
                command.Parameters.AddWithValue("@leaseName", leaseName);
                command.Parameters.AddWithValue("@holder", holder);
                command.Parameters.AddWithValue("@now", nowTicks);
                command.Parameters.AddWithValue("@expiresAt", expiresAtTicks);

                return await command.ExecuteScalarAsync(ct).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);

        if (winner is not string)
        {
            return null;
        }

        return new LeaseHandle(
            _connectionFactory,
            _tableName,
            leaseName,
            holder,
            _leaseDuration,
            _renewInterval,
            _logger,
            _timeProvider);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }

    private static string CreateHolderIdentity()
    {
        return $"{Environment.MachineName}:{Environment.ProcessId}:{SqliteValueEncoding.FormatGuid(Guid.NewGuid())}";
    }

    /// <summary>
    ///     Holds one acquired lease row for the lifetime of the pass that acquired it, renewing it in the background.
    /// </summary>
    private sealed class LeaseHandle : IRecurringCommandLeaseHandle
    {
        private readonly SqliteConnectionFactory _connectionFactory;

        private readonly string _tableName;

        private readonly string _leaseName;

        private readonly string _holder;

        private readonly TimeSpan _leaseDuration;

        private readonly TimeSpan _renewInterval;

        private readonly ILogger<SqliteRecurringCommandLease> _logger;

        private readonly TimeProvider _timeProvider;

        private readonly CancellationTokenSource _renewalLifetime = new();

        private readonly CancellationTokenSource _leaseLostLifetime = new();

        private readonly CancellationToken _leaseLost;

        private readonly Task _renewal;

        private int _disposed;

        /// <summary>
        ///     Creates a handle for one acquired lease row and starts background renewal for it.
        /// </summary>
        /// <param name="connectionFactory">The SQLite connection factory.</param>
        /// <param name="tableName">The quoted leases table name.</param>
        /// <param name="leaseName">The lease name this handle holds.</param>
        /// <param name="holder">The holder identity recorded on the row.</param>
        /// <param name="leaseDuration">How long one acquisition holds the lease before it must be renewed.</param>
        /// <param name="renewInterval">How often the row is renewed while the handle is alive.</param>
        /// <param name="logger">Records renewal failures and stolen leases.</param>
        /// <param name="timeProvider">The clock used for UTC tick timestamps and renewal delays.</param>
        /// <exception cref="ArgumentNullException">
        ///     <paramref name="connectionFactory" />, <paramref name="logger" />, or <paramref name="timeProvider" /> is
        ///     <see langword="null" />.
        /// </exception>
        /// <exception cref="ArgumentException">
        ///     <paramref name="tableName" />, <paramref name="leaseName" />, or <paramref name="holder" /> is null, empty,
        ///     or whitespace.
        /// </exception>
        public LeaseHandle(
            SqliteConnectionFactory connectionFactory,
            string tableName,
            string leaseName,
            string holder,
            TimeSpan leaseDuration,
            TimeSpan renewInterval,
            ILogger<SqliteRecurringCommandLease> logger,
            TimeProvider timeProvider)
        {
            ArgumentNullException.ThrowIfNull(connectionFactory);
            ArgumentException.ThrowIfNullOrWhiteSpace(tableName);
            ArgumentException.ThrowIfNullOrWhiteSpace(leaseName);
            ArgumentException.ThrowIfNullOrWhiteSpace(holder);
            ArgumentNullException.ThrowIfNull(logger);
            ArgumentNullException.ThrowIfNull(timeProvider);

            _connectionFactory = connectionFactory;
            _tableName = tableName;
            _leaseName = leaseName;
            _holder = holder;
            _leaseDuration = leaseDuration;
            _renewInterval = renewInterval;
            _logger = logger;
            _timeProvider = timeProvider;
            _leaseLost = _leaseLostLifetime.Token;
            _renewal = RenewLoopAsync(_renewalLifetime.Token);
        }

        /// <inheritdoc />
        public CancellationToken LeaseLost => _leaseLost;

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1)
            {
                return;
            }

            _renewalLifetime.Cancel();

            try
            {
                await _renewal.ConfigureAwait(false);
            }
            finally
            {
                _renewalLifetime.Dispose();
                _leaseLostLifetime.Dispose();
            }

            var sql = $"""
                       DELETE FROM {_tableName}
                       WHERE lease_name = @leaseName AND holder = @holder;
                       """;

            await _connectionFactory.ExecuteWriteAsync(
                async (connection, transaction, ct) =>
                {
                    using var command = connection.CreateCommand();
                    command.Transaction = transaction;
                    command.CommandText = sql;
                    command.Parameters.AddWithValue("@leaseName", _leaseName);
                    command.Parameters.AddWithValue("@holder", _holder);

                    await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                },
                CancellationToken.None).ConfigureAwait(false);
        }

        private async Task RenewLoopAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(_renewInterval, _timeProvider, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                bool renewed;

                try
                {
                    renewed = await RenewOnceAsync().ConfigureAwait(false);
                }
#pragma warning disable CA1031 // Background renewal loop has no caller to report to; failures signal LeaseLost and stop renewal so the lease expires cleanly.
                catch (Exception exception)
                {
                    SqliteRecurringLeaseLogMessages.LeaseRenewalFailed(_logger, _leaseName, exception);
                    SignalLeaseLost();
                    return;
                }
#pragma warning restore CA1031

                if (!renewed)
                {
                    SqliteRecurringLeaseLogMessages.LeaseRenewalStolen(_logger, _leaseName, _holder);
                    SignalLeaseLost();
                    return;
                }
            }
        }

        private void SignalLeaseLost()
        {
            try
            {
                _leaseLostLifetime.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The handle was disposed concurrently; the pass is already past its last loss check.
            }
        }

        private Task<bool> RenewOnceAsync()
        {
            var sql = $"""
                       UPDATE {_tableName}
                       SET expires_at = @expiresAt,
                           renewed_at = @now
                       WHERE lease_name = @leaseName AND holder = @holder;
                       """;

            return _connectionFactory.ExecuteWriteAsync(
                async (connection, transaction, ct) =>
                {
                    var now = _timeProvider.GetUtcNow();
                    var nowTicks = SqliteValueEncoding.ToUtcTicks(now);
                    var expiresAtTicks = SqliteValueEncoding.ToUtcTicks(now + _leaseDuration);

                    using var command = connection.CreateCommand();
                    command.Transaction = transaction;
                    command.CommandText = sql;
                    command.Parameters.AddWithValue("@leaseName", _leaseName);
                    command.Parameters.AddWithValue("@holder", _holder);
                    command.Parameters.AddWithValue("@now", nowTicks);
                    command.Parameters.AddWithValue("@expiresAt", expiresAtTicks);

                    return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false) == 1;
                },
                CancellationToken.None);
        }
    }
}
