using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Commands;

/// <summary>
///     Provides a unique file-backed SQLite database and removes its WAL sidecars after every test.
/// </summary>
internal sealed class SqliteTestDatabase : IAsyncDisposable, IDisposable
{
    /// <summary>
    ///     Gets the absolute path of the database file.
    /// </summary>
    public string Path { get; } = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(),
        $"litebus-sqlite-integration-{Guid.NewGuid():N}.db");

    /// <summary>
    ///     Gets the connection string shared by independent worker factories.
    /// </summary>
    public string ConnectionString { get; }

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteTestDatabase" /> class.
    /// </summary>
    public SqliteTestDatabase()
    {
        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            DefaultTimeout = 30,
            Pooling = true
        }.ToString();
    }

    /// <summary>
    ///     Creates an independent factory that opens separate connections to this database.
    /// </summary>
    /// <param name="pragmaOptions">Optional pragma and retry settings for the worker.</param>
    /// <returns>A factory owned by the caller.</returns>
    public SqliteConnectionFactory CreateFactory(SqlitePragmaOptions? pragmaOptions = null)
    {
        return new SqliteConnectionFactory(ConnectionString, pragmaOptions);
    }

    /// <summary>
    ///     Opens an independent connection with a busy timeout for direct schema and row assertions.
    /// </summary>
    /// <param name="cancellationToken">A token that cancels opening the connection.</param>
    /// <returns>An open connection owned by the caller.</returns>
    public async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqliteConnection(ConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA busy_timeout = 30000;";
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        return connection;
    }

    /// <summary>
    ///     Executes a non-query statement on an independent connection.
    /// </summary>
    /// <param name="sql">The SQL statement to execute.</param>
    /// <param name="cancellationToken">A token that cancels the statement.</param>
    /// <returns>A task that completes after the statement commits.</returns>
    public async Task ExecuteNonQueryAsync(string sql, CancellationToken cancellationToken = default)
    {
        using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Executes a scalar statement on an independent connection.
    /// </summary>
    /// <param name="sql">The SQL statement to execute.</param>
    /// <param name="cancellationToken">A token that cancels the statement.</param>
    /// <returns>The scalar value, or <see langword="null" /> when the statement returns no value.</returns>
    public async Task<object?> ExecuteScalarAsync(string sql, CancellationToken cancellationToken = default)
    {
        using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        string[] candidates = [Path, $"{Path}-wal", $"{Path}-shm", $"{Path}-journal"];

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                File.Delete(candidate);
            }
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
