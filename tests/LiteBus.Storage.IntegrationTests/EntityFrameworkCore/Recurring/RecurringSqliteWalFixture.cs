using LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace LiteBus.Storage.IntegrationTests.EntityFrameworkCore.Recurring;

/// <summary>
///     Provides an isolated file-backed SQLite database in WAL journal mode for recurring Entity Framework Core tests.
/// </summary>
public sealed class RecurringSqliteWalFixture : IAsyncLifetime
{
    /// <summary>
    ///     The database file deleted when the fixture is disposed.
    /// </summary>
    private string? _databasePath;

    /// <summary>
    ///     Gets the connection string used by independent store contexts.
    /// </summary>
    public string ConnectionString { get; private set; } = string.Empty;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _databasePath = Path.Combine(Path.GetTempPath(), $"litebus-ef-recurring-{Guid.NewGuid():N}.db");
        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            DefaultTimeout = 30,
            Pooling = false
        }.ToString();

        var connection = new SqliteConnection(ConnectionString);
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            var command = connection.CreateCommand();
            await using (command.ConfigureAwait(false))
            {
                command.CommandText = "PRAGMA journal_mode=WAL;";
                await command.ExecuteScalarAsync().ConfigureAwait(false);
            }
        }

        var setup = CreateContext(StoreOptions());
        await using (setup.ConfigureAwait(false))
        {
            await setup.Database.EnsureCreatedAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();

        if (_databasePath is not null)
        {
            string[] suffixes = ["", "-wal", "-shm"];
            foreach (var suffix in suffixes)
            {
                var path = _databasePath + suffix;

                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>
    ///     Creates the options used by the SQLite recurring contract tests.
    /// </summary>
    /// <returns>The recurring lease options.</returns>
    internal static EntityFrameworkCoreRecurringLeaseOptions StoreOptions()
    {
        return new EntityFrameworkCoreRecurringLeaseOptions
        {
            TableName = "recurring_leases_ef_sqlite_tests",
            OccurrenceTableName = "recurring_occurrences_ef_sqlite_tests",
            LeaseDuration = TimeSpan.FromMinutes(10),
            RenewInterval = TimeSpan.FromSeconds(10),
            Provider = EfCoreStorageProvider.Sqlite
        };
    }

    /// <summary>
    ///     Creates a fresh context connected to the isolated SQLite database.
    /// </summary>
    /// <param name="options">The recurring lease options that describe the model.</param>
    /// <returns>The configured context.</returns>
    internal IntegrationRecurringDbContext CreateContext(EntityFrameworkCoreRecurringLeaseOptions? options = null)
    {
        var storeOptions = options ?? StoreOptions();
        var builder = new DbContextOptionsBuilder<IntegrationRecurringDbContext>()
            .UseSqlite(ConnectionString)
            .ReplaceService<IModelCacheKeyFactory, IntegrationRecurringDbContext.ModelCacheKeyFactory>();

        return new IntegrationRecurringDbContext(
            builder.Options,
            storeOptions,
            EfCoreStorageProvider.Sqlite);
    }

    /// <summary>
    ///     Creates the recurring tables when needed and removes occurrence rows before one contract case.
    /// </summary>
    /// <returns>A task that completes when the occurrence table is empty.</returns>
    internal async Task ResetOccurrencesAsync()
    {
        var options = StoreOptions();
        var context = CreateContext(options);
        await using (context.ConfigureAwait(false))
        {
            await context.Database.EnsureCreatedAsync().ConfigureAwait(false);
            await context.RecurringOccurrences.ExecuteDeleteAsync().ConfigureAwait(false);
        }
    }
}
