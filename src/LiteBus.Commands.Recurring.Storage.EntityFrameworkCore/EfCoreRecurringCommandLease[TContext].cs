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
    private static readonly SemaphoreSlim InMemoryLeaseLock = new(1, 1);

    private readonly Func<CancellationToken, Task<TContext>> _contextFactory;

    private readonly EntityFrameworkCoreRecurringLeaseOptions _options;

    private readonly string _holder;

    private readonly ILogger<EfCoreRecurringCommandLease<TContext>> _logger;

    private readonly TimeProvider _timeProvider;

    private readonly bool _useExplicitClock;

    /// <summary>
    ///     Creates the lease with an EF Core context factory that supplies one context per lease operation.
    /// </summary>
    /// <param name="dbContextFactory">Factory that creates one context per lease operation.</param>
    /// <param name="options">Lease table and timing options; a new default instance when <see langword="null" />.</param>
    /// <param name="logger">Logger for renewal warnings; renewal warnings are discarded when <see langword="null" />.</param>
    /// <param name="timeProvider">
    ///     Optional clock for delays and deterministic lease expiry tests; when <see langword="null" />, relational
    ///     providers read the authoritative database clock.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="dbContextFactory" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">A configured table name is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A configured lease or renewal duration is zero or negative, or the renewal interval is set at or above the lease duration.</exception>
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
    ///     Creates the lease with a context factory delegate that supplies one context per lease operation.
    /// </summary>
    /// <param name="contextFactory">Delegate that creates one context per lease operation.</param>
    /// <param name="options">Lease table and timing options; a new default instance when <see langword="null" />.</param>
    /// <param name="logger">Logger for renewal warnings; renewal warnings are discarded when <see langword="null" />.</param>
    /// <param name="timeProvider">
    ///     Optional clock for delays and deterministic lease expiry tests; when <see langword="null" />, relational
    ///     providers read the authoritative database clock.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="contextFactory" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">A configured table name is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A configured lease or renewal duration is zero or negative, or the renewal interval is set at or above the lease duration.</exception>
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

    private static string QuoteIdentifier(EfCoreStorageProvider provider, string identifier)
    {
        return provider switch
        {
            EfCoreStorageProvider.SqlServer => $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]",
            EfCoreStorageProvider.MySql => $"`{identifier.Replace("`", "``", StringComparison.Ordinal)}`",
            _ => $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\""
        };
    }

    private static void AddParameter(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private static string CreateHolderIdentity()
    {
        return $"{Environment.MachineName}:{Environment.ProcessId}:{Guid.NewGuid():N}";
    }

    /// <summary>
    ///     Holds one acquired lease row for the lifetime of the pass that acquired it, renewing it in the background.
    /// </summary>
    private sealed class LeaseHandle : IRecurringCommandLeaseHandle
    {
        private readonly Func<CancellationToken, Task<TContext>> _contextFactory;

        private readonly EntityFrameworkCoreRecurringLeaseOptions _options;

        private readonly string _leaseName;

        private readonly string _holder;

        private readonly ILogger<EfCoreRecurringCommandLease<TContext>> _logger;

        private readonly TimeProvider _timeProvider;

        private readonly bool _useExplicitClock;

        private readonly CancellationTokenSource _renewalLifetime = new();

        private readonly CancellationTokenSource _leaseLostLifetime = new();

        private readonly CancellationToken _leaseLost;

        private readonly Task _renewal;

        private int _disposed;

        /// <summary>
        ///     Creates the handle for one acquired lease and starts its background renewal loop.
        /// </summary>
        /// <param name="contextFactory">Factory that creates one context per renewal and release operation.</param>
        /// <param name="options">Lease table and timing options.</param>
        /// <param name="leaseName">Name of the acquired lease.</param>
        /// <param name="holder">Identity of the holder that acquired the lease.</param>
        /// <param name="logger">Logger for renewal failures and stolen-lease warnings.</param>
        /// <param name="timeProvider">Clock used for renewal delays and expiry.</param>
        /// <param name="useExplicitClock">Whether to read time from <paramref name="timeProvider" /> instead of the database clock.</param>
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
