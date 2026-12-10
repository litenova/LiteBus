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

    /// <summary>
    ///     Confirms disposing without commit rolls back the staged context and ambient writes together.
    /// </summary>
    [Fact]
    public async Task DisposeAsync_WithoutCommit_ShouldRollBackStagedWrites()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);

            using var factory = new SqliteConnectionFactory($"Data Source={path}");
            using var dbContext = CreateDbContext(path);
            var unitOfWork = new EfCoreSqliteUnitOfWork<SqliteProbeDbContext>(dbContext, factory);

            await unitOfWork.BeginAsync().ConfigureAwait(false);

            dbContext.Probes.Add(new SqliteProbe { Payload = "disposed" });
            unitOfWork.TryGetCurrent(out var connection, out var transaction).Should().BeTrue();
            using (var command = connection!.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "INSERT INTO ambient_probes (payload) VALUES ('disposed');";
                await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            await unitOfWork.DisposeAsync().ConfigureAwait(false);

            unitOfWork.TryGetCurrent(out _, out _).Should().BeFalse();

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
    ///     Confirms a second begin on the active unit of work keeps the current transaction instead of starting
    ///     another one, and begin works again after commit.
    /// </summary>
    [Fact]
    public async Task BeginAsync_WhenTransactionAlreadyActive_ShouldKeepTheCurrentTransaction()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);

            using var factory = new SqliteConnectionFactory($"Data Source={path}");
            using var dbContext = CreateDbContext(path);
            using var unitOfWork = new EfCoreSqliteUnitOfWork<SqliteProbeDbContext>(dbContext, factory);

            await unitOfWork.BeginAsync().ConfigureAwait(false);
            unitOfWork.TryGetCurrent(out var firstConnection, out var firstTransaction).Should().BeTrue();

            await unitOfWork.BeginAsync().ConfigureAwait(false);

            unitOfWork.TryGetCurrent(out var secondConnection, out var secondTransaction).Should().BeTrue();
            secondConnection.Should().BeSameAs(firstConnection);
            secondTransaction.Should().BeSameAs(firstTransaction);

            dbContext.Probes.Add(new SqliteProbe { Payload = "begun-twice" });
            using (var command = secondConnection!.CreateCommand())
            {
                command.Transaction = secondTransaction;
                command.CommandText = "INSERT INTO ambient_probes (payload) VALUES ('begun-twice');";
                await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            await unitOfWork.CommitAsync().ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            var probes = await verifier.Probes.ToListAsync().ConfigureAwait(false);
            probes.Should().ContainSingle().Which.Payload.Should().Be("begun-twice");
            (await CountAmbientProbesAsync(path).ConfigureAwait(false)).Should().Be(1);

            await unitOfWork.BeginAsync().ConfigureAwait(false);
            unitOfWork.TryGetCurrent(out _, out _).Should().BeTrue();
            await unitOfWork.RollbackAsync().ConfigureAwait(false);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms a second unit of work waits on the per-database write gate until the holder commits, then
    ///     commits its own writes after the holder's.
    /// </summary>
    [Fact]
    public async Task BeginAsync_WhenAnotherUnitOfWorkHoldsTheWriteGate_ShouldWaitUntilItCommits()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);

            using var factory = new SqliteConnectionFactory($"Data Source={path}");
            using var firstContext = CreateDbContext(path);
            using var secondContext = CreateDbContext(path);
            using var firstUnitOfWork = new EfCoreSqliteUnitOfWork<SqliteProbeDbContext>(firstContext, factory);
            using var secondUnitOfWork = new EfCoreSqliteUnitOfWork<SqliteProbeDbContext>(secondContext, factory);

            await firstUnitOfWork.BeginAsync().ConfigureAwait(false);

            firstContext.Probes.Add(new SqliteProbe { Payload = "first" });
            firstUnitOfWork.TryGetCurrent(out var firstConnection, out var firstTransaction).Should().BeTrue();
            using (var command = firstConnection!.CreateCommand())
            {
                command.Transaction = firstTransaction;
                command.CommandText = "INSERT INTO ambient_probes (payload) VALUES ('first');";
                await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            var secondBegin = secondUnitOfWork.BeginAsync();

            // The write gate is held by the first unit of work, so the second begin cannot complete yet; the
            // fixed delay only proves that non-completion, never that the begin eventually happens.
            await Task.Delay(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);
            secondBegin.IsCompleted.Should().BeFalse();

            await firstUnitOfWork.CommitAsync().ConfigureAwait(false);
            await secondBegin.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

            secondContext.Probes.Add(new SqliteProbe { Payload = "second" });
            secondUnitOfWork.TryGetCurrent(out var secondConnection, out var secondTransaction).Should().BeTrue();
            using (var command = secondConnection!.CreateCommand())
            {
                command.Transaction = secondTransaction;
                command.CommandText = "INSERT INTO ambient_probes (payload) VALUES ('second');";
                await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            await secondUnitOfWork.CommitAsync().ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            var payloads = await verifier.Probes
                .OrderBy(probe => probe.Id)
                .Select(probe => probe.Payload)
                .ToListAsync()
                .ConfigureAwait(false);
            payloads.Should().Equal("first", "second");
            (await CountAmbientProbesAsync(path).ConfigureAwait(false)).Should().Be(2);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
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
