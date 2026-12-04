using System;
using System.Data;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.UnitTests.Sqlite;

/// <summary>
///     Verifies connection leasing, pragma initialization, transactional writes, and borrowed connection lifetime.
/// </summary>
public sealed class SqliteConnectionFactoryTests
{
    /// <summary>
    ///     Verifies that a plain in-memory anchor keeps its schema across successive connection leases.
    /// </summary>
    /// <returns>A task that completes when both leases have been exercised.</returns>
    [Fact]
    public async Task Plain_memory_anchor_persists_schema_across_multiple_leases()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");

        await using (factory.ConfigureAwait(false))
        {
            using (var first = await factory.OpenConnectionAsync().ConfigureAwait(false))
            {
                await ExecuteAsync(
                        first.Connection,
                        "CREATE TABLE retained (id INTEGER PRIMARY KEY);",
                        CancellationToken.None)
                    .ConfigureAwait(false);
                await ExecuteAsync(
                        first.Connection,
                        "INSERT INTO retained (id) VALUES (1);",
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }

            using var second = await factory.OpenConnectionAsync().ConfigureAwait(false);

            second.Connection.State.Should().Be(ConnectionState.Open);
            (await CountAsync(second.Connection, "retained", CancellationToken.None).ConfigureAwait(false))
                .Should().Be(1);
        }
    }

    /// <summary>
    ///     Verifies that a file-backed database is opened with WAL, foreign keys, and the configured busy timeout.
    /// </summary>
    /// <returns>A task that completes when the pragmas have been read back.</returns>
    [Fact]
    public async Task File_backed_connection_initializes_the_configured_pragmas()
    {
        var path = NewDatabasePath();
        var factory = new SqliteConnectionFactory($"Data Source={path}");

        try
        {
            using var lease = await factory.OpenConnectionAsync().ConfigureAwait(false);

            (await ScalarAsync(lease.Connection, "PRAGMA journal_mode;", CancellationToken.None).ConfigureAwait(false))
                .Should().Be("wal");
            (await ScalarAsync(lease.Connection, "PRAGMA foreign_keys;", CancellationToken.None).ConfigureAwait(false))
                .Should().Be(1L);
            (await ScalarAsync(lease.Connection, "PRAGMA busy_timeout;", CancellationToken.None).ConfigureAwait(false))
                .Should().Be(15000L);
            (await ScalarAsync(lease.Connection, "PRAGMA synchronous;", CancellationToken.None).ConfigureAwait(false))
                .Should().Be(1L);
        }
        finally
        {
            await factory.DisposeAsync().ConfigureAwait(false);
            SqliteConnection.ClearAllPools();
            DeleteDatabase(path);
        }
    }

    /// <summary>
    ///     Verifies that a successful write commits and returns the value produced by the action.
    /// </summary>
    /// <returns>A task that completes when the committed row has been read back.</returns>
    [Fact]
    public async Task ExecuteWriteAsync_commits_a_successful_action_and_returns_its_result()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");

        await using (factory.ConfigureAwait(false))
        {
            using (var lease = await factory.OpenConnectionAsync().ConfigureAwait(false))
            {
                await ExecuteAsync(
                        lease.Connection,
                        "CREATE TABLE written (id INTEGER PRIMARY KEY, value TEXT NOT NULL);",
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }

            var result = await factory.ExecuteWriteAsync(
                    async (connection, transaction, cancellationToken) =>
                    {
                        using var command = connection.CreateCommand();
                        command.Transaction = transaction;
                        command.CommandText = "INSERT INTO written (id, value) VALUES (1, 'committed');";
                        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                        return 42;
                    })
                .ConfigureAwait(false);

            result.Should().Be(42);

            using var verify = await factory.OpenConnectionAsync().ConfigureAwait(false);
            (await CountAsync(verify.Connection, "written", CancellationToken.None).ConfigureAwait(false))
                .Should().Be(1);
        }
    }

    /// <summary>
    ///     Verifies that a write action that throws leaves no committed row behind.
    /// </summary>
    /// <returns>A task that completes when the rollback has been verified.</returns>
    [Fact]
    public async Task ExecuteWriteAsync_rolls_back_when_the_action_throws()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");

        await using (factory.ConfigureAwait(false))
        {
            using (var lease = await factory.OpenConnectionAsync().ConfigureAwait(false))
            {
                await ExecuteAsync(
                        lease.Connection,
                        "CREATE TABLE rolled_back (id INTEGER PRIMARY KEY);",
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }

            var act = async () => await factory.ExecuteWriteAsync<int>(
                    async (connection, transaction, cancellationToken) =>
                    {
                        using var command = connection.CreateCommand();
                        command.Transaction = transaction;
                        command.CommandText = "INSERT INTO rolled_back (id) VALUES (9);";
                        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                        throw new InvalidOperationException("rejected");
                    })
                .ConfigureAwait(false);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("rejected")
                .ConfigureAwait(false);

            using var verify = await factory.OpenConnectionAsync().ConfigureAwait(false);
            (await CountAsync(verify.Connection, "rolled_back", CancellationToken.None).ConfigureAwait(false))
                .Should().Be(0);
        }
    }

    /// <summary>
    ///     Verifies that a caller supplied connection is borrowed rather than disposed with the factory.
    /// </summary>
    /// <returns>A task that completes when the connection is still usable after factory disposal.</returns>
    [Fact]
    public async Task Existing_connection_is_not_disposed_with_the_factory()
    {
        var existing = new SqliteConnection("Data Source=:memory:");

        await using (existing.ConfigureAwait(false))
        {
            await existing.OpenAsync().ConfigureAwait(false);

            var factory = new SqliteConnectionFactory(
                new SqliteConnectionOptions { ExistingConnection = existing });

            try
            {
                using (var lease = await factory.OpenConnectionAsync().ConfigureAwait(false))
                {
                    lease.Connection.Should().BeSameAs(existing);
                    await ExecuteAsync(
                            lease.Connection,
                            "CREATE TABLE borrowed (id INTEGER PRIMARY KEY);",
                            CancellationToken.None)
                        .ConfigureAwait(false);
                }

                await factory.DisposeAsync().ConfigureAwait(false);

                existing.State.Should().Be(ConnectionState.Open);
                await ExecuteAsync(
                        existing,
                        "INSERT INTO borrowed (id) VALUES (7);",
                        CancellationToken.None)
                    .ConfigureAwait(false);
                (await CountAsync(existing, "borrowed", CancellationToken.None).ConfigureAwait(false))
                    .Should().Be(1);
            }
            finally
            {
                await factory.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Executes a non-query statement against an open SQLite connection.
    /// </summary>
    /// <param name="connection">The open connection.</param>
    /// <param name="sql">The statement to execute.</param>
    /// <param name="cancellationToken">A token used to cancel execution.</param>
    /// <returns>A task that completes when the statement has executed.</returns>
    private static async Task ExecuteAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Returns the scalar produced by a statement executed against an open connection.
    /// </summary>
    /// <param name="connection">The open connection.</param>
    /// <param name="sql">The statement to execute.</param>
    /// <param name="cancellationToken">A token used to cancel execution.</param>
    /// <returns>The scalar value, or <see langword="null" /> when the statement returned no row.</returns>
    private static async Task<object?> ScalarAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Counts the rows in a named table.
    /// </summary>
    /// <param name="connection">The open connection.</param>
    /// <param name="table">The unquoted table name.</param>
    /// <param name="cancellationToken">A token used to cancel execution.</param>
    /// <returns>The number of rows in the table.</returns>
    private static async Task<long> CountAsync(
        SqliteConnection connection,
        string table,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(table)};";
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Creates a unique path for a temporary SQLite database file.
    /// </summary>
    /// <returns>The absolute path of the temporary database.</returns>
    private static string NewDatabasePath()
    {
        return Path.Combine(Path.GetTempPath(), $"litebus-sqlite-{Guid.NewGuid():N}.db");
    }

    /// <summary>
    ///     Removes a temporary SQLite database and its WAL sidecar files.
    /// </summary>
    /// <param name="path">The path of the main database file.</param>
    private static void DeleteDatabase(string path)
    {
        string[] candidates = [path, $"{path}-wal", $"{path}-shm"];

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                File.Delete(candidate);
            }
        }
    }
}
