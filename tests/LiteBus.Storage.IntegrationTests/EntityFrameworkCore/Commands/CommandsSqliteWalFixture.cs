using LiteBus.Commands.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace LiteBus.Storage.IntegrationTests.EntityFrameworkCore.Commands;

/// <summary>
///     Provides an isolated file-backed SQLite database in WAL journal mode for command Entity Framework Core tests.
/// </summary>
public sealed class CommandsSqliteWalFixture : IAsyncLifetime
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
        _databasePath = Path.Combine(Path.GetTempPath(), $"litebus-ef-commands-{Guid.NewGuid():N}.db");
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
    /// <returns>The idempotency store options.</returns>
    internal static EntityFrameworkCoreIdempotencyStoreOptions StoreOptions()
    {
        return new EntityFrameworkCoreIdempotencyStoreOptions
        {
            TableName = "idempotency_ef_sqlite_tests",
            Provider = EfCoreStorageProvider.Sqlite
        };
    }

    /// <summary>
    ///     Creates a fresh context connected to the isolated SQLite database.
    /// </summary>
    /// <returns>The configured context.</returns>
    internal IntegrationIdempotencyDbContext CreateContext()
    {
        var builder = new DbContextOptionsBuilder<IntegrationIdempotencyDbContext>()
            .UseSqlite(ConnectionString)
            .ReplaceService<IModelCacheKeyFactory, IntegrationIdempotencyDbContext.ModelCacheKeyFactory>();

        return new IntegrationIdempotencyDbContext(builder.Options, StoreOptions(), EfCoreStorageProvider.Sqlite);
    }

    /// <summary>
    ///     Creates the idempotency table when needed and removes its rows before one contract case.
    /// </summary>
    /// <returns>A task that completes when the table is empty.</returns>
    internal async Task ResetAsync()
    {
        var context = CreateContext();
        await using (context.ConfigureAwait(false))
        {
            await context.Database.EnsureCreatedAsync().ConfigureAwait(false);
            await context.IdempotencyRecords.ExecuteDeleteAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Creates one context per idempotency store operation.
    /// </summary>
    internal sealed class TestContextFactory : IDbContextFactory<IntegrationIdempotencyDbContext>
    {
        /// <summary>
        ///     The fixture that owns the SQLite database.
        /// </summary>
        private readonly CommandsSqliteWalFixture _fixture;

        /// <summary>
        ///     Initializes a new instance of the <see cref="TestContextFactory" /> class.
        /// </summary>
        /// <param name="fixture">The fixture that owns the SQLite database.</param>
        public TestContextFactory(CommandsSqliteWalFixture fixture)
        {
            _fixture = fixture;
        }

        /// <inheritdoc />
        public IntegrationIdempotencyDbContext CreateDbContext()
        {
            return _fixture.CreateContext();
        }

        /// <inheritdoc />
        public Task<IntegrationIdempotencyDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(CreateDbContext());
        }
    }
}
