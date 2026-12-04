using LiteBus.Commands;
using LiteBus.Storage.EntityFrameworkCore.Sqlite;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.UnitTests;

/// <summary>
///     Verifies the Entity Framework Core SQLite unit of work commits and rolls back atomically.
/// </summary>
public sealed class EfCoreSqliteUnitOfWorkTests
{
    /// <summary>
    ///     Confirms commit persists the database context changes and the ambient SQLite writes together.
    /// </summary>
    [Fact]
    public async Task CommitAsync_WhenEntityFrameworkCoreAndAmbientWritesAreStaged_ShouldPersistBothAtomically()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);

            using var factory = new SqliteConnectionFactory($"Data Source={path}");
            using var dbContext = CreateDbContext(path);
            using var unitOfWork = new EfCoreSqliteUnitOfWork<SqliteProbeDbContext>(dbContext, factory);

            await unitOfWork.BeginAsync().ConfigureAwait(false);

            dbContext.Probes.Add(new SqliteProbe { Payload = "committed" });
            unitOfWork.TryGetCurrent(out var connection, out var transaction).Should().BeTrue();
            using (var command = connection!.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "INSERT INTO ambient_probes (payload) VALUES ('committed');";
                await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            await unitOfWork.CommitAsync().ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            var probes = await verifier.Probes.ToListAsync().ConfigureAwait(false);
            probes.Should().ContainSingle().Which.Payload.Should().Be("committed");
            (await CountAmbientProbesAsync(path).ConfigureAwait(false)).Should().Be(1);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms rollback discards the database context changes and the ambient SQLite writes together.
    /// </summary>
    [Fact]
    public async Task RollbackAsync_WhenEntityFrameworkCoreAndAmbientWritesAreStaged_ShouldDiscardBoth()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);

            using var factory = new SqliteConnectionFactory($"Data Source={path}");
            using var dbContext = CreateDbContext(path);
            using var unitOfWork = new EfCoreSqliteUnitOfWork<SqliteProbeDbContext>(dbContext, factory);

            await unitOfWork.BeginAsync().ConfigureAwait(false);

            dbContext.Probes.Add(new SqliteProbe { Payload = "rolled-back" });
            unitOfWork.TryGetCurrent(out var connection, out var transaction).Should().BeTrue();
            using (var command = connection!.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "INSERT INTO ambient_probes (payload) VALUES ('rolled-back');";
                await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            await unitOfWork.RollbackAsync().ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            (await verifier.Probes.ToListAsync().ConfigureAwait(false)).Should().BeEmpty();
            (await CountAmbientProbesAsync(path).ConfigureAwait(false)).Should().Be(0);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms the ambient transaction is advertised only while the unit-of-work transaction is open.
    /// </summary>
    [Fact]
    public async Task TryGetCurrent_BeforeBeginAndAfterCommit_ShouldReportNoActiveTransaction()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);

            using var factory = new SqliteConnectionFactory($"Data Source={path}");
            using var dbContext = CreateDbContext(path);
            using var unitOfWork = new EfCoreSqliteUnitOfWork<SqliteProbeDbContext>(dbContext, factory);

            unitOfWork.TryGetCurrent(out _, out _).Should().BeFalse();

            await unitOfWork.BeginAsync().ConfigureAwait(false);

            unitOfWork.TryGetCurrent(out var connection, out var transaction).Should().BeTrue();
            connection.Should().NotBeNull();
            transaction.Should().NotBeNull();

            await unitOfWork.CommitAsync().ConfigureAwait(false);

            unitOfWork.TryGetCurrent(out _, out _).Should().BeFalse();
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms commit without begin completes without writing outside a transaction.
    /// </summary>
    [Fact]
    public async Task CommitAsync_WithoutBegin_ShouldCompleteWithoutWriting()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);

            using var factory = new SqliteConnectionFactory($"Data Source={path}");
            using var dbContext = CreateDbContext(path);
            using var unitOfWork = new EfCoreSqliteUnitOfWork<SqliteProbeDbContext>(dbContext, factory);

            dbContext.Probes.Add(new SqliteProbe { Payload = "unbegun" });

            await unitOfWork.CommitAsync().ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            (await verifier.Probes.ToListAsync().ConfigureAwait(false)).Should().BeEmpty();
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms begin rejects a database context that does not use the SQLite provider.
    /// </summary>
    [Fact]
    public async Task BeginAsync_WhenDatabaseContextUsesAnotherProvider_ShouldThrowInvalidOperationException()
    {
        var options = new DbContextOptionsBuilder<SqliteProbeDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        using var dbContext = new SqliteProbeDbContext(options);
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        using var unitOfWork = new EfCoreSqliteUnitOfWork<SqliteProbeDbContext>(dbContext, factory);

        var begin = () => unitOfWork.BeginAsync();

        await begin.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms the builder extension registers the unit of work and returns the builder for chaining.
    /// </summary>
    [Fact]
    public void UseEfCoreSqliteUnitOfWork_WithConnectionFactory_ShouldReturnBuilderForChaining()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var builder = new CommandModuleBuilder();

        var result = builder.UseEfCoreSqliteUnitOfWork<SqliteProbeDbContext>(factory);

        result.Should().BeSameAs(builder);
    }

    private static string CreateDatabasePath()
    {
        return Path.Combine(Path.GetTempPath(), $"litebus-efcore-sqlite-{Guid.NewGuid():N}.db");
    }

    private static SqliteProbeDbContext CreateDbContext(string path)
    {
        var options = new DbContextOptionsBuilder<SqliteProbeDbContext>()
            .UseSqlite($"Data Source={path}")
            .Options;
        return new SqliteProbeDbContext(options);
    }

    private static async Task EnsureSchemaAsync(string path)
    {
        using (var dbContext = CreateDbContext(path))
        {
            await dbContext.Database.EnsureCreatedAsync().ConfigureAwait(false);
        }

        using var factory = new SqliteConnectionFactory($"Data Source={path}");
        using var lease = await factory.OpenConnectionAsync().ConfigureAwait(false);
        using var command = lease.Connection.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS ambient_probes (id INTEGER PRIMARY KEY AUTOINCREMENT, payload TEXT NOT NULL);";
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task<long> CountAmbientProbesAsync(string path)
    {
        using var connection = new SqliteConnection($"Data Source={path}");
        await connection.OpenAsync().ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM ambient_probes;";
        var result = await command.ExecuteScalarAsync().ConfigureAwait(false);
        return result is long count ? count : 0L;
    }

    private static void DeleteDatabaseFiles(string path)
    {
        SqliteConnection.ClearAllPools();
        string[] candidates = [path, path + "-wal", path + "-shm", path + "-journal"];
        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                File.Delete(candidate);
            }
        }
    }

    private sealed class SqliteProbeDbContext : DbContext
    {
        public SqliteProbeDbContext(DbContextOptions<SqliteProbeDbContext> options)
            : base(options)
        {
        }

        public DbSet<SqliteProbe> Probes => Set<SqliteProbe>();
    }

    private sealed class SqliteProbe
    {
        public int Id { get; set; }

        public string Payload { get; set; } = string.Empty;
    }
}
