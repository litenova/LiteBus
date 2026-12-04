using System;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore.Stores;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;

/// <summary>
///     Acquires and renews recurring command single-flight leases through an Entity Framework Core
///     <typeparamref name="TContext" />.
/// </summary>
/// <typeparam name="TContext">The application database context type implementing <see cref="IRecurringDbContext" />.</typeparam>
public sealed class EfCoreRecurringCommandLease<TContext> : IRecurringCommandLease
    where TContext : DbContext, IRecurringDbContext
{
    /// <summary>
    ///     Serializes in-memory recurring lease operations across all instances in the current process.
    /// </summary>
    private static readonly SemaphoreSlim InMemoryLeaseLock = new(1, 1);

    /// <summary>
    ///     Creates a database context for each lease operation.
    /// </summary>
    private readonly Func<CancellationToken, Task<TContext>> _contextFactory;

    /// <summary>
    ///     The validated lease timing and table options.
    /// </summary>
    private readonly EntityFrameworkCoreRecurringLeaseOptions _options;

    /// <summary>
    ///     The holder identity recorded on rows this instance acquires.
    /// </summary>
    private readonly string _holder;

    /// <summary>
    ///     Records renewal failures and stolen leases.
    /// </summary>
    private readonly ILogger<EfCoreRecurringCommandLease<TContext>> _logger;

    /// <summary>
    ///     The clock used for lease delays and optional deterministic timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Whether an explicit <see cref="TimeProvider" /> was supplied by the caller instead of reading the database clock.
    /// </summary>
    private readonly bool _useExplicitClock;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreRecurringCommandLease{TContext}" /> class using an EF Core
    ///     context factory.
    /// </summary>
    /// <param name="dbContextFactory">The factory that creates one context per lease operation.</param>
    /// <param name="options">Optional lease table and timing options.</param>
    /// <param name="logger">Optional logger for renewal warnings.</param>
    /// <param name="timeProvider">
    ///     Optional clock for delays and deterministic lease expiry tests; when <see langword="null" />, relational
    ///     providers read the authoritative database clock.
    /// </param>
    public EfCoreRecurringCommandLease(
        IDbContextFactory<TContext> dbContextFactory,
        EntityFrameworkCoreRecurringLeaseOptions? options = null,
        ILogger<EfCoreRecurringCommandLease<TContext>>? logger = null,
        TimeProvider? timeProvider = null)
        : this(
            token => dbContextFactory?.CreateDbContextAsync(token)
                ?? throw new ArgumentNullException(nameof(dbContextFactory)),
            options,
            logger,
            timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreRecurringCommandLease{TContext}" /> class using a custom
    ///     context factory delegate.
    /// </summary>
    /// <param name="contextFactory">The delegate that creates one context per lease operation.</param>
    /// <param name="options">Optional lease table and timing options.</param>
    /// <param name="logger">Optional logger for renewal warnings.</param>
    /// <param name="timeProvider">Optional clock for delays and deterministic lease expiry.</param>
    public EfCoreRecurringCommandLease(
        Func<CancellationToken, Task<TContext>> contextFactory,
        EntityFrameworkCoreRecurringLeaseOptions? options = null,
        ILogger<EfCoreRecurringCommandLease<TContext>>? logger = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);

        options ??= new EntityFrameworkCoreRecurringLeaseOptions();
        options.Validate();

        _contextFactory = contextFactory;
        _options = options;
        _holder = CreateHolderIdentity();
        _logger = logger ?? NullLogger<EfCoreRecurringCommandLease<TContext>>.Instance;
        _useExplicitClock = timeProvider is not null;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<IRecurringCommandLeaseHandle?> TryAcquireAsync(string leaseName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leaseName);

        var dbContext = await _contextFactory(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var provider = EfCoreProviderResolver.Resolve(dbContext, _options.Provider);

            bool acquired;

            if (provider == EfCoreStorageProvider.InMemory)
            {
                acquired = await TryAcquireInMemoryAsync(dbContext, leaseName, cancellationToken).ConfigureAwait(false);
            }
            else if (provider == EfCoreStorageProvider.Sqlite)
            {
                acquired = await TryAcquireSqliteAsync(dbContext, leaseName, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                acquired = await TryAcquireRelationalAsync(dbContext, provider, leaseName, cancellationToken).ConfigureAwait(false);
            }

            if (!acquired)
            {
                return null;
            }

            return new LeaseHandle(
                _contextFactory,
                _options,
                leaseName,
                _holder,
                _logger,
                _timeProvider,
                _useExplicitClock);
        }
    }

    /// <summary>
    ///     Reads the current UTC instant from the explicit clock or the relational database clock.
    /// </summary>
    /// <param name="dbContext">The database context.</param>
    /// <param name="provider">The resolved storage provider.</param>
    /// <param name="cancellationToken">A token that cancels the read.</param>
    /// <returns>The current UTC timestamp.</returns>
    private async Task<DateTimeOffset> GetUtcNowAsync(
        DbContext dbContext,
        EfCoreStorageProvider provider,
        CancellationToken cancellationToken)
    {
        if (_useExplicitClock || provider == EfCoreStorageProvider.InMemory)
        {
            return _timeProvider.GetUtcNow();
        }

        return await EfCoreDatabaseClock.GetUtcNowAsync(dbContext, provider, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Attempts to acquire a lease row on SQLite using <c>BEGIN IMMEDIATE</c> and
    ///     <c>INSERT ... ON CONFLICT DO UPDATE ... WHERE expires_at &lt;= @now RETURNING lease_name</c>.
    /// </summary>
    /// <param name="dbContext">The SQLite database context.</param>
    /// <param name="leaseName">The lease name.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns><see langword="true" /> when this holder acquired the lease; otherwise, <see langword="false" />.</returns>
    private async Task<bool> TryAcquireSqliteAsync(
        DbContext dbContext,
        string leaseName,
        CancellationToken cancellationToken)
    {
        var now = await GetUtcNowAsync(dbContext, EfCoreStorageProvider.Sqlite, cancellationToken).ConfigureAwait(false);
        var expiresAt = now.Add(_options.LeaseDuration);
        var metadata = ResolveLeaseMetadata(dbContext, EfCoreStorageProvider.Sqlite, _options);

        var connection = dbContext.Database.GetDbConnection();
        var shouldClose = connection.State == ConnectionState.Closed;

        if (shouldClose)
        {
            await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        var startedTransaction = false;

        try
        {
            if (dbContext.Database.CurrentTransaction is null)
            {
                using var beginCommand = connection.CreateCommand();
                beginCommand.CommandText = "BEGIN IMMEDIATE;";
                await beginCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                startedTransaction = true;
            }

            using var command = connection.CreateCommand();
            command.CommandText =
                $"INSERT INTO {metadata.QualifiedTableName} " +
                $"({metadata.LeaseNameColumn}, {metadata.HolderColumn}, {metadata.AcquiredAtColumn}, {metadata.ExpiresAtColumn}, {metadata.RenewedAtColumn}) " +
                "VALUES (@leaseName, @holder, @now, @expiresAt, @now) " +
                $"ON CONFLICT ({metadata.LeaseNameColumn}) DO UPDATE " +
                $"SET {metadata.HolderColumn} = EXCLUDED.{metadata.HolderColumn}, " +
                $"{metadata.AcquiredAtColumn} = EXCLUDED.{metadata.AcquiredAtColumn}, " +
                $"{metadata.ExpiresAtColumn} = EXCLUDED.{metadata.ExpiresAtColumn}, " +
                $"{metadata.RenewedAtColumn} = EXCLUDED.{metadata.RenewedAtColumn} " +
                $"WHERE {metadata.QualifiedTableName}.{metadata.ExpiresAtColumn} <= @now " +
                $"RETURNING {metadata.LeaseNameColumn};";

            AddParameter(command, "@leaseName", leaseName);
            AddParameter(command, "@holder", _holder);
            AddParameter(command, "@now", metadata.UsesTicks ? now.UtcTicks : now);
            AddParameter(command, "@expiresAt", metadata.UsesTicks ? expiresAt.UtcTicks : expiresAt);

            var winner = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);

            if (startedTransaction)
            {
                using var commitCommand = connection.CreateCommand();
                commitCommand.CommandText = "COMMIT;";
                await commitCommand.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
                startedTransaction = false;
            }

            return winner is string;
        }
        catch
        {
            if (startedTransaction)
            {
                using var rollbackCommand = connection.CreateCommand();
                rollbackCommand.CommandText = "ROLLBACK;";
                await rollbackCommand.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
            }

            throw;
        }
        finally
        {
            if (shouldClose)
            {
                await dbContext.Database.CloseConnectionAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Attempts to acquire a lease row on non-SQLite relational providers.
    /// </summary>
    /// <param name="dbContext">The relational database context.</param>
    /// <param name="provider">The resolved relational provider.</param>
    /// <param name="leaseName">The lease name.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns><see langword="true" /> when this holder acquired the lease; otherwise, <see langword="false" />.</returns>
    private async Task<bool> TryAcquireRelationalAsync(
        DbContext dbContext,
        EfCoreStorageProvider provider,
        string leaseName,
        CancellationToken cancellationToken)
    {
        var now = await GetUtcNowAsync(dbContext, provider, cancellationToken).ConfigureAwait(false);
        var expiresAt = now.Add(_options.LeaseDuration);
        var metadata = ResolveLeaseMetadata(dbContext, provider, _options);

        if (provider == EfCoreStorageProvider.PostgreSql)
        {
            var sql =
                $"INSERT INTO {metadata.QualifiedTableName} " +
                $"({metadata.LeaseNameColumn}, {metadata.HolderColumn}, {metadata.AcquiredAtColumn}, {metadata.ExpiresAtColumn}, {metadata.RenewedAtColumn}) " +
                "VALUES ({0}, {1}, {2}, {3}, {2}) " +
                $"ON CONFLICT ({metadata.LeaseNameColumn}) DO UPDATE " +
                $"SET {metadata.HolderColumn} = EXCLUDED.{metadata.HolderColumn}, " +
                $"{metadata.AcquiredAtColumn} = EXCLUDED.{metadata.AcquiredAtColumn}, " +
                $"{metadata.ExpiresAtColumn} = EXCLUDED.{metadata.ExpiresAtColumn}, " +
                $"{metadata.RenewedAtColumn} = EXCLUDED.{metadata.RenewedAtColumn} " +
                $"WHERE {metadata.QualifiedTableName}.{metadata.ExpiresAtColumn} <= {{2}} " +
                $"RETURNING {metadata.LeaseNameColumn};";

            var winners = await dbContext.Database
                .SqlQueryRaw<string>(sql, leaseName, _holder, now, expiresAt)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return winners.Count > 0;
        }

        if (provider == EfCoreStorageProvider.SqlServer)
        {
            var sql =
                $"MERGE INTO {metadata.QualifiedTableName} WITH (HOLDLOCK) AS target " +
                "USING (SELECT {0} AS lease_name) AS source " +
                $"ON target.{metadata.LeaseNameColumn} = source.lease_name " +
                $"WHEN MATCHED AND target.{metadata.ExpiresAtColumn} <= {{2}} THEN " +
                $"UPDATE SET {metadata.HolderColumn} = {{1}}, {metadata.AcquiredAtColumn} = {{2}}, {metadata.ExpiresAtColumn} = {{3}}, {metadata.RenewedAtColumn} = {{2}} " +
                "WHEN NOT MATCHED THEN " +
                $"INSERT ({metadata.LeaseNameColumn}, {metadata.HolderColumn}, {metadata.AcquiredAtColumn}, {metadata.ExpiresAtColumn}, {metadata.RenewedAtColumn}) " +
                "VALUES ({0}, {1}, {2}, {3}, {2}) " +
                $"OUTPUT INSERTED.{metadata.LeaseNameColumn};";

            var winners = await dbContext.Database
                .SqlQueryRaw<string>(sql, leaseName, _holder, now, expiresAt)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return winners.Count > 0;
        }

        // Portable relational fallback (for example MySQL): attempt insert, or take over an expired lease atomically.
        var entity = new RecurringLeaseEntity
        {
            LeaseName = leaseName,
            Holder = _holder,
            AcquiredAt = now,
            ExpiresAt = expiresAt,
            RenewedAt = now
        };

        dbContext.Set<RecurringLeaseEntity>().Add(entity);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException exception) when (EfCoreUniqueViolation.IsUniqueViolation(exception))
        {
            dbContext.Entry(entity).State = EntityState.Detached;
        }

        var takenOver = await dbContext.Set<RecurringLeaseEntity>()
            .Where(lease => lease.LeaseName == leaseName && lease.ExpiresAt <= now)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(lease => lease.Holder, _holder)
                    .SetProperty(lease => lease.AcquiredAt, now)
                    .SetProperty(lease => lease.ExpiresAt, expiresAt)
                    .SetProperty(lease => lease.RenewedAt, now),
                cancellationToken)
            .ConfigureAwait(false);

        return takenOver == 1;
    }

    /// <summary>
    ///     Attempts to acquire a lease row on the EF Core in-memory provider under a process-wide lock.
    /// </summary>
    /// <param name="dbContext">The in-memory database context.</param>
    /// <param name="leaseName">The lease name.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns><see langword="true" /> when this holder acquired the lease; otherwise, <see langword="false" />.</returns>
    private async Task<bool> TryAcquireInMemoryAsync(
        DbContext dbContext,
        string leaseName,
        CancellationToken cancellationToken)
    {
        await InMemoryLeaseLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var now = _timeProvider.GetUtcNow();
            var expiresAt = now.Add(_options.LeaseDuration);

            var existing = await dbContext.Set<RecurringLeaseEntity>()
                .SingleOrDefaultAsync(lease => lease.LeaseName == leaseName, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                dbContext.Set<RecurringLeaseEntity>().Add(new RecurringLeaseEntity
                {
                    LeaseName = leaseName,
                    Holder = _holder,
                    AcquiredAt = now,
                    ExpiresAt = expiresAt,
                    RenewedAt = now
                });

                await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }

            if (existing.ExpiresAt > now)
            {
                return false;
            }

            existing.Holder = _holder;
            existing.AcquiredAt = now;
            existing.ExpiresAt = expiresAt;
            existing.RenewedAt = now;

            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            InMemoryLeaseLock.Release();
        }
    }

    /// <summary>
    ///     Resolves quoted table and column names and timestamp encoding from the EF Core model.
    /// </summary>
    /// <param name="dbContext">The database context whose model describes <see cref="RecurringLeaseEntity" />.</param>
    /// <param name="provider">The resolved storage provider.</param>
    /// <param name="options">The lease options providing fallback names.</param>
    /// <returns>The resolved lease table metadata.</returns>
    private static LeaseTableMetadata ResolveLeaseMetadata(
        DbContext dbContext,
        EfCoreStorageProvider provider,
        EntityFrameworkCoreRecurringLeaseOptions options)
    {
        var entityType = dbContext.Model.FindEntityType(typeof(RecurringLeaseEntity));
        var tableName = entityType?.GetTableName() ?? options.TableName;
        var schemaName = entityType?.GetSchema() ?? options.SchemaName;

        if (string.IsNullOrWhiteSpace(schemaName))
        {
            schemaName = EfCoreProviderResolver.GetRecommendedDefaultSchema(provider);
        }

        var qualifiedTableName = EfCoreRelationalTableQualifier.Qualify(provider, schemaName, tableName);
        var expiresAtProperty = entityType?.FindProperty(nameof(RecurringLeaseEntity.ExpiresAt));
        var usesTicks = provider == EfCoreStorageProvider.Sqlite &&
                        expiresAtProperty?.GetValueConverter()?.ProviderClrType == typeof(long);

        return new LeaseTableMetadata(
            qualifiedTableName,
            QuoteIdentifier(provider, entityType?.FindProperty(nameof(RecurringLeaseEntity.LeaseName))?.GetColumnName() ?? "lease_name"),
            QuoteIdentifier(provider, entityType?.FindProperty(nameof(RecurringLeaseEntity.Holder))?.GetColumnName() ?? "holder"),
            QuoteIdentifier(provider, entityType?.FindProperty(nameof(RecurringLeaseEntity.AcquiredAt))?.GetColumnName() ?? "acquired_at"),
            QuoteIdentifier(provider, expiresAtProperty?.GetColumnName() ?? "expires_at"),
            QuoteIdentifier(provider, entityType?.FindProperty(nameof(RecurringLeaseEntity.RenewedAt))?.GetColumnName() ?? "renewed_at"),
            usesTicks);
    }

    /// <summary>
    ///     Quotes a column identifier using the target provider's syntax.
    /// </summary>
    /// <param name="provider">The storage provider.</param>
    /// <param name="identifier">The unquoted column identifier.</param>
    /// <returns>The quoted identifier.</returns>
    private static string QuoteIdentifier(EfCoreStorageProvider provider, string identifier)
    {
        return provider switch
        {
            EfCoreStorageProvider.SqlServer => $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]",
            EfCoreStorageProvider.MySql => $"`{identifier.Replace("`", "``", StringComparison.Ordinal)}`",
            _ => $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\""
        };
    }

    /// <summary>
    ///     Adds a named parameter to an ADO.NET command.
    /// </summary>
    /// <param name="command">The command receiving the parameter.</param>
    /// <param name="name">The parameter name.</param>
    /// <param name="value">The parameter value.</param>
    private static void AddParameter(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    /// <summary>
    ///     Creates the holder identity recorded on rows this instance acquires.
    /// </summary>
    /// <returns>The machine name plus the process id plus a per-instance GUID.</returns>
    private static string CreateHolderIdentity()
    {
        return $"{Environment.MachineName}:{Environment.ProcessId}:{Guid.NewGuid():N}";
    }

    /// <summary>
    ///     Holds one acquired lease row for the lifetime of the pass that acquired it, renewing it in the background.
    /// </summary>
    private sealed class LeaseHandle : IRecurringCommandLeaseHandle
    {
        /// <summary>
        ///     The context factory used to open one context per renewal and release statement.
        /// </summary>
        private readonly Func<CancellationToken, Task<TContext>> _contextFactory;

        /// <summary>
        ///     The validated lease options.
        /// </summary>
        private readonly EntityFrameworkCoreRecurringLeaseOptions _options;

        /// <summary>
        ///     The lease name this handle holds.
        /// </summary>
        private readonly string _leaseName;

        /// <summary>
        ///     The holder identity recorded on the row.
        /// </summary>
        private readonly string _holder;

        /// <summary>
        ///     Records renewal failures and stolen leases.
        /// </summary>
        private readonly ILogger<EfCoreRecurringCommandLease<TContext>> _logger;

        /// <summary>
        ///     The clock used for renewal delays and optional explicit timestamps.
        /// </summary>
        private readonly TimeProvider _timeProvider;

        /// <summary>
        ///     Whether an explicit clock should be read instead of the relational database clock.
        /// </summary>
        private readonly bool _useExplicitClock;

        /// <summary>
        ///     Stops the background renewal loop when the handle is disposed.
        /// </summary>
        private readonly CancellationTokenSource _renewalLifetime = new();

        /// <summary>
        ///     Signals the handle's loss token when a renewal finds the lease taken or fails.
        /// </summary>
        private readonly CancellationTokenSource _leaseLostLifetime = new();

        /// <summary>
        ///     The cached loss token handed out by <see cref="LeaseLost" />, still pollable after dispose.
        /// </summary>
        private readonly CancellationToken _leaseLost;

        /// <summary>
        ///     The background renewal loop, awaited on dispose so no renewal races the release delete.
        /// </summary>
        private readonly Task _renewal;

        /// <summary>
        ///     Tracks whether the handle has already been disposed.
        /// </summary>
        private int _disposed;

        /// <summary>
        ///     Initializes a new instance of the <see cref="LeaseHandle" /> class and starts its renewal loop.
        /// </summary>
        /// <param name="contextFactory">The context factory for renewal and release.</param>
        /// <param name="options">The lease options.</param>
        /// <param name="leaseName">The lease name.</param>
        /// <param name="holder">The holder identity.</param>
        /// <param name="logger">The logger.</param>
        /// <param name="timeProvider">The clock used for delays.</param>
        /// <param name="useExplicitClock">Whether to use <paramref name="timeProvider" /> instead of the database clock.</param>
        public LeaseHandle(
            Func<CancellationToken, Task<TContext>> contextFactory,
            EntityFrameworkCoreRecurringLeaseOptions options,
            string leaseName,
            string holder,
            ILogger<EfCoreRecurringCommandLease<TContext>> logger,
            TimeProvider timeProvider,
            bool useExplicitClock)
        {
            _contextFactory = contextFactory;
            _options = options;
            _leaseName = leaseName;
            _holder = holder;
            _logger = logger;
            _timeProvider = timeProvider;
            _useExplicitClock = useExplicitClock;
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

            var dbContext = await _contextFactory(CancellationToken.None).ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
                var provider = EfCoreProviderResolver.Resolve(dbContext, _options.Provider);

                if (provider == EfCoreStorageProvider.InMemory)
                {
                    await InMemoryLeaseLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);

                    try
                    {
                        var entity = await dbContext.Set<RecurringLeaseEntity>()
                            .SingleOrDefaultAsync(
                                lease => lease.LeaseName == _leaseName && lease.Holder == _holder,
                                CancellationToken.None)
                            .ConfigureAwait(false);

                        if (entity is not null)
                        {
                            dbContext.Set<RecurringLeaseEntity>().Remove(entity);
                            await dbContext.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
                        }
                    }
                    finally
                    {
                        InMemoryLeaseLock.Release();
                    }

                    return;
                }

                await dbContext.Set<RecurringLeaseEntity>()
                    .Where(lease => lease.LeaseName == _leaseName && lease.Holder == _holder)
                    .ExecuteDeleteAsync(CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }

        /// <summary>
        ///     Periodically renews the lease until disposed, lost, or failed.
        /// </summary>
        /// <param name="cancellationToken">A token cancelled on dispose.</param>
        /// <returns>A task representing the background loop.</returns>
        private async Task RenewLoopAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(_options.EffectiveRenewInterval, _timeProvider, cancellationToken).ConfigureAwait(false);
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
#pragma warning disable CA1031 // Background renewal loops have no caller; any renewal failure signals LeaseLost and exits.
                catch (Exception exception)
                {
                    EfCoreRecurringLeaseLogMessages.LeaseRenewalFailed(_logger, _leaseName, exception);
                    SignalLeaseLost();
                    return;
                }
#pragma warning restore CA1031

                if (!renewed)
                {
                    EfCoreRecurringLeaseLogMessages.LeaseRenewalStolen(_logger, _leaseName, _holder);
                    SignalLeaseLost();
                    return;
                }
            }
        }

        /// <summary>
        ///     Extends the lease expiration when this holder still owns it.
        /// </summary>
        /// <returns><see langword="true" /> when renewed; <see langword="false" /> when stolen or removed.</returns>
        private async Task<bool> RenewOnceAsync()
        {
            var dbContext = await _contextFactory(CancellationToken.None).ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
                var provider = EfCoreProviderResolver.Resolve(dbContext, _options.Provider);
                var now = _useExplicitClock || provider == EfCoreStorageProvider.InMemory
                    ? _timeProvider.GetUtcNow()
                    : await EfCoreDatabaseClock.GetUtcNowAsync(dbContext, provider, CancellationToken.None).ConfigureAwait(false);
                var expiresAt = now.Add(_options.LeaseDuration);

                if (provider == EfCoreStorageProvider.InMemory)
                {
                    await InMemoryLeaseLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);

                    try
                    {
                        var entity = await dbContext.Set<RecurringLeaseEntity>()
                            .SingleOrDefaultAsync(
                                lease => lease.LeaseName == _leaseName && lease.Holder == _holder,
                                CancellationToken.None)
                            .ConfigureAwait(false);

                        if (entity is null)
                        {
                            return false;
                        }

                        entity.ExpiresAt = expiresAt;
                        entity.RenewedAt = now;
                        await dbContext.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
                        return true;
                    }
                    finally
                    {
                        InMemoryLeaseLock.Release();
                    }
                }

                if (provider == EfCoreStorageProvider.Sqlite)
                {
                    return await RenewSqliteAsync(dbContext, now, expiresAt).ConfigureAwait(false);
                }

                var affected = await dbContext.Set<RecurringLeaseEntity>()
                    .Where(lease => lease.LeaseName == _leaseName && lease.Holder == _holder)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(lease => lease.ExpiresAt, expiresAt)
                            .SetProperty(lease => lease.RenewedAt, now),
                        CancellationToken.None)
                    .ConfigureAwait(false);

                return affected == 1;
            }
        }

        /// <summary>
        ///     Renews a SQLite lease row atomically inside a <c>BEGIN IMMEDIATE</c> transaction.
        /// </summary>
        /// <param name="dbContext">The SQLite database context.</param>
        /// <param name="now">The current UTC timestamp.</param>
        /// <param name="expiresAt">The new lease expiration timestamp.</param>
        /// <returns><see langword="true" /> when this holder still owned the row and renewed it; otherwise, <see langword="false" />.</returns>
        private async Task<bool> RenewSqliteAsync(DbContext dbContext, DateTimeOffset now, DateTimeOffset expiresAt)
        {
            var metadata = ResolveLeaseMetadata(dbContext, EfCoreStorageProvider.Sqlite, _options);
            var connection = dbContext.Database.GetDbConnection();
            var shouldClose = connection.State == ConnectionState.Closed;

            if (shouldClose)
            {
                await dbContext.Database.OpenConnectionAsync(CancellationToken.None).ConfigureAwait(false);
            }

            var startedTransaction = false;

            try
            {
                if (dbContext.Database.CurrentTransaction is null)
                {
                    using var beginCommand = connection.CreateCommand();
                    beginCommand.CommandText = "BEGIN IMMEDIATE;";
                    await beginCommand.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
                    startedTransaction = true;
                }

                using var command = connection.CreateCommand();
                command.CommandText =
                    $"UPDATE {metadata.QualifiedTableName} " +
                    $"SET {metadata.ExpiresAtColumn} = @expiresAt, {metadata.RenewedAtColumn} = @now " +
                    $"WHERE {metadata.LeaseNameColumn} = @leaseName AND {metadata.HolderColumn} = @holder;";

                AddParameter(command, "@expiresAt", metadata.UsesTicks ? expiresAt.UtcTicks : expiresAt);
                AddParameter(command, "@now", metadata.UsesTicks ? now.UtcTicks : now);
                AddParameter(command, "@leaseName", _leaseName);
                AddParameter(command, "@holder", _holder);

                var updated = await command.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);

                if (startedTransaction)
                {
                    using var commitCommand = connection.CreateCommand();
                    commitCommand.CommandText = "COMMIT;";
                    await commitCommand.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
                    startedTransaction = false;
                }

                return updated == 1;
            }
            catch
            {
                if (startedTransaction)
                {
                    using var rollbackCommand = connection.CreateCommand();
                    rollbackCommand.CommandText = "ROLLBACK;";
                    await rollbackCommand.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
                }

                throw;
            }
            finally
            {
                if (shouldClose)
                {
                    await dbContext.Database.CloseConnectionAsync().ConfigureAwait(false);
                }
            }
        }

        /// <summary>
        ///     Cancels the handle's loss token so the active pass observes lease loss.
        /// </summary>
        private void SignalLeaseLost()
        {
            try
            {
                _leaseLostLifetime.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The handle was disposed concurrently.
            }
        }
    }

    /// <summary>
    ///     Holds resolved SQL identifiers and timestamp storage format for <see cref="RecurringLeaseEntity" />.
    /// </summary>
    /// <param name="QualifiedTableName">The provider-quoted qualified table name.</param>
    /// <param name="LeaseNameColumn">The quoted lease-name column.</param>
    /// <param name="HolderColumn">The quoted holder column.</param>
    /// <param name="AcquiredAtColumn">The quoted acquired-at column.</param>
    /// <param name="ExpiresAtColumn">The quoted expires-at column.</param>
    /// <param name="RenewedAtColumn">The quoted renewed-at column.</param>
    /// <param name="UsesTicks">Whether SQLite timestamps are stored as <see cref="long" /> UTC ticks.</param>
    private sealed record LeaseTableMetadata(
        string QualifiedTableName,
        string LeaseNameColumn,
        string HolderColumn,
        string AcquiredAtColumn,
        string ExpiresAtColumn,
        string RenewedAtColumn,
        bool UsesTicks);
}
