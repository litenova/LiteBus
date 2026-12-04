using LiteBus.Saga.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace LiteBus.Storage.IntegrationTests.EntityFrameworkCore.Saga;

/// <summary>
///     Provides an isolated file-backed SQLite database in WAL journal mode for saga Entity Framework Core tests.
/// </summary>
public sealed class SagaSqliteWalFixture : IAsyncLifetime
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
        _databasePath = Path.Combine(Path.GetTempPath(), $"litebus-ef-saga-{Guid.NewGuid():N}.db");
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
    ///     Creates the store options used by the SQLite contract tests.
    /// </summary>
    /// <returns>The saga store options.</returns>
    internal static EntityFrameworkCoreSagaStoreOptions StoreOptions()
    {
        return new EntityFrameworkCoreSagaStoreOptions
        {
            TableName = "saga_states_ef_sqlite_tests",
            Provider = EfCoreStorageProvider.Sqlite
        };
    }

    /// <summary>
    ///     Creates a fresh context connected to the isolated SQLite database.
    /// </summary>
    /// <returns>The configured context.</returns>
    internal IntegrationSagaDbContext CreateContext()
    {
        var builder = new DbContextOptionsBuilder<IntegrationSagaDbContext>()
            .UseSqlite(ConnectionString)
            .ReplaceService<IModelCacheKeyFactory, IntegrationSagaDbContext.ModelCacheKeyFactory>();

        return new IntegrationSagaDbContext(builder.Options, StoreOptions(), EfCoreStorageProvider.Sqlite);
    }

    /// <summary>
    ///     Creates the saga table when needed and removes its rows before one contract case.
    /// </summary>
    /// <returns>A task that completes when the table is empty.</returns>
    internal async Task ResetAsync()
    {
        var context = CreateContext();
        await using (context.ConfigureAwait(false))
        {
            await context.Database.EnsureCreatedAsync().ConfigureAwait(false);
            await context.SagaStates.ExecuteDeleteAsync().ConfigureAwait(false);
        }
    }
}
