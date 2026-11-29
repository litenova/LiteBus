using System;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore.Stores;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;

/// <summary>
///     Records and queries recurring loop occurrences through an Entity Framework Core <typeparamref name="TContext" />.
/// </summary>
/// <typeparam name="TContext">The application database context type implementing <see cref="IRecurringDbContext" />.</typeparam>
public sealed class EfCoreRecurringOccurrenceStore<TContext> : IRecurringOccurrenceStore
    where TContext : DbContext, IRecurringDbContext
{
    /// <summary>
    ///     Serializes in-memory occurrence writes across all instances in the current process.
    /// </summary>
    private static readonly SemaphoreSlim InMemoryLock = new(1, 1);

    /// <summary>
    ///     Creates a database context for each store operation.
    /// </summary>
    private readonly Func<CancellationToken, Task<TContext>> _contextFactory;

    /// <summary>
    ///     The options controlling table names and provider override.
    /// </summary>
    private readonly EntityFrameworkCoreRecurringLeaseOptions _options;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreRecurringOccurrenceStore{TContext}" /> class using an EF Core
    ///     context factory.
    /// </summary>
    /// <param name="dbContextFactory">The factory that creates one context per store operation.</param>
    /// <param name="options">Optional store options.</param>
    public EfCoreRecurringOccurrenceStore(
        IDbContextFactory<TContext> dbContextFactory,
        EntityFrameworkCoreRecurringLeaseOptions? options = null)
        : this(
            token => dbContextFactory?.CreateDbContextAsync(token)
                ?? throw new ArgumentNullException(nameof(dbContextFactory)),
            options)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreRecurringOccurrenceStore{TContext}" /> class using a custom
    ///     context factory delegate.
    /// </summary>
    /// <param name="contextFactory">The delegate that creates one context per store operation.</param>
    /// <param name="options">Optional store options.</param>
    public EfCoreRecurringOccurrenceStore(
        Func<CancellationToken, Task<TContext>> contextFactory,
        EntityFrameworkCoreRecurringLeaseOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);

        options ??= new EntityFrameworkCoreRecurringLeaseOptions();
        options.Validate();

        _contextFactory = contextFactory;
        _options = options;
    }

    /// <inheritdoc />
    public async ValueTask<bool> TryRecordAsync(RecurringOccurrence occurrence, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(occurrence);
        ArgumentException.ThrowIfNullOrWhiteSpace(occurrence.LoopName);
        ArgumentException.ThrowIfNullOrWhiteSpace(occurrence.OccurrenceKey);

        var dbContext = await _contextFactory(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var provider = EfCoreProviderResolver.Resolve(dbContext, _options.Provider);

            if (provider == EfCoreStorageProvider.InMemory)
            {
                return await TryRecordInMemoryAsync(dbContext, occurrence, cancellationToken).ConfigureAwait(false);
            }

            if (provider == EfCoreStorageProvider.Sqlite)
            {
                return await TryRecordSqliteAsync(dbContext, occurrence, cancellationToken).ConfigureAwait(false);
            }

            dbContext.Set<RecurringOccurrenceEntity>().Add(new RecurringOccurrenceEntity
            {
                OccurrenceKey = occurrence.OccurrenceKey,
                LoopName = occurrence.LoopName,
                TenantId = occurrence.TenantId,
                ScheduledAt = occurrence.ScheduledAt,
                RecordedAt = occurrence.RecordedAt
            });

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (DbUpdateException exception) when (EfCoreUniqueViolation.IsUniqueViolation(exception))
            {
                return false;
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask<RecurringOccurrence?> GetLastAsync(string loopName, string? tenantId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(loopName);

        var dbContext = await _contextFactory(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var entity = await dbContext.Set<RecurringOccurrenceEntity>()
                .AsNoTracking()
                .Where(occurrence => occurrence.LoopName == loopName && occurrence.TenantId == tenantId)
                .OrderByDescending(occurrence => occurrence.ScheduledAt)
                .ThenByDescending(occurrence => occurrence.RecordedAt)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (entity is null)
            {
                return null;
            }

            return new RecurringOccurrence(
                entity.LoopName,
                entity.TenantId,
                entity.OccurrenceKey,
                entity.ScheduledAt,
                entity.RecordedAt);
        }
    }

    /// <summary>
    ///     Records an occurrence on SQLite with <c>INSERT ... ON CONFLICT DO NOTHING</c>.
    /// </summary>
    /// <param name="dbContext">The SQLite database context.</param>
    /// <param name="occurrence">The occurrence to record.</param>
    /// <param name="cancellationToken">A token that cancels the write.</param>
    /// <returns><see langword="true" /> when inserted; <see langword="false" /> when already recorded.</returns>
    private async Task<bool> TryRecordSqliteAsync(
        DbContext dbContext,
        RecurringOccurrence occurrence,
        CancellationToken cancellationToken)
    {
        var entityType = dbContext.Model.FindEntityType(typeof(RecurringOccurrenceEntity));
        var tableName = entityType?.GetTableName() ?? _options.OccurrenceTableName;
        var qualifiedTableName = EfCoreRelationalTableQualifier.Qualify(EfCoreStorageProvider.Sqlite, string.Empty, tableName);

        var scheduledAtProperty = entityType?.FindProperty(nameof(RecurringOccurrenceEntity.ScheduledAt));
        var usesTicks = scheduledAtProperty?.GetValueConverter()?.ProviderClrType == typeof(long);

        var keyColumn = QuoteSqliteIdentifier(entityType?.FindProperty(nameof(RecurringOccurrenceEntity.OccurrenceKey))?.GetColumnName() ?? "occurrence_key");
        var loopColumn = QuoteSqliteIdentifier(entityType?.FindProperty(nameof(RecurringOccurrenceEntity.LoopName))?.GetColumnName() ?? "loop_name");
        var tenantColumn = QuoteSqliteIdentifier(entityType?.FindProperty(nameof(RecurringOccurrenceEntity.TenantId))?.GetColumnName() ?? "tenant_id");
        var scheduledColumn = QuoteSqliteIdentifier(scheduledAtProperty?.GetColumnName() ?? "scheduled_at");
        var recordedColumn = QuoteSqliteIdentifier(entityType?.FindProperty(nameof(RecurringOccurrenceEntity.RecordedAt))?.GetColumnName() ?? "recorded_at");

        var connection = dbContext.Database.GetDbConnection();
        var shouldClose = connection.State == ConnectionState.Closed;

        if (shouldClose)
        {
            await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            using var command = connection.CreateCommand();
            command.CommandText =
                $"INSERT INTO {qualifiedTableName} ({keyColumn}, {loopColumn}, {tenantColumn}, {scheduledColumn}, {recordedColumn}) " +
                "VALUES (@occurrenceKey, @loopName, @tenantId, @scheduledAt, @recordedAt) " +
                $"ON CONFLICT ({keyColumn}) DO NOTHING;";

            AddParameter(command, "@occurrenceKey", occurrence.OccurrenceKey);
            AddParameter(command, "@loopName", occurrence.LoopName);
            AddParameter(command, "@tenantId", (object?) occurrence.TenantId ?? DBNull.Value);
            AddParameter(command, "@scheduledAt", usesTicks ? occurrence.ScheduledAt.UtcTicks : occurrence.ScheduledAt);
            AddParameter(command, "@recordedAt", usesTicks ? occurrence.RecordedAt.UtcTicks : occurrence.RecordedAt);

            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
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
    ///     Records an occurrence on the in-memory provider under a process-wide lock.
    /// </summary>
    /// <param name="dbContext">The in-memory database context.</param>
    /// <param name="occurrence">The occurrence to record.</param>
    /// <param name="cancellationToken">A token that cancels the write.</param>
    /// <returns><see langword="true" /> when inserted; <see langword="false" /> when already recorded.</returns>
    private static async Task<bool> TryRecordInMemoryAsync(
        DbContext dbContext,
        RecurringOccurrence occurrence,
        CancellationToken cancellationToken)
    {
        await InMemoryLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var exists = await dbContext.Set<RecurringOccurrenceEntity>()
                .AnyAsync(candidate => candidate.OccurrenceKey == occurrence.OccurrenceKey, cancellationToken)
                .ConfigureAwait(false);

            if (exists)
            {
                return false;
            }

            dbContext.Set<RecurringOccurrenceEntity>().Add(new RecurringOccurrenceEntity
            {
                OccurrenceKey = occurrence.OccurrenceKey,
                LoopName = occurrence.LoopName,
                TenantId = occurrence.TenantId,
                ScheduledAt = occurrence.ScheduledAt,
                RecordedAt = occurrence.RecordedAt
            });

            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            InMemoryLock.Release();
        }
    }

    /// <summary>
    ///     Quotes one SQLite identifier safely.
    /// </summary>
    /// <param name="identifier">The unquoted column identifier.</param>
    /// <returns>The double-quoted SQLite identifier.</returns>
    private static string QuoteSqliteIdentifier(string identifier)
    {
        return $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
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
}
