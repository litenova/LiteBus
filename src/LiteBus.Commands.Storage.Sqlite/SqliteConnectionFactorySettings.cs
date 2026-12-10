using System;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Captures a configured <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> and its ownership state for SQLite module builders.
/// </summary>
internal sealed class SqliteConnectionFactorySettings
{
    /// <summary>
    ///     Gets the configured SQLite connection factory, or <see langword="null" /> when not yet configured.
    /// </summary>
    internal SqliteConnectionFactory? ConnectionFactory { get; private set; }

    /// <summary>
    ///     Gets a value indicating whether the module created <see cref="ConnectionFactory" /> and owns its disposal.
    /// </summary>
    internal bool OwnsConnectionFactory { get; private set; }

    /// <summary>
    ///     Configures an application-owned <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" />.
    /// </summary>
    /// <param name="connectionFactory">The connection factory owned by the caller.</param>
    internal void UseConnectionFactory(SqliteConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ConnectionFactory = connectionFactory;
        OwnsConnectionFactory = false;
    }

    /// <summary>
    ///     Creates a module-owned <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> from a connection string.
    /// </summary>
    /// <param name="connectionString">The SQLite connection string.</param>
    /// <param name="pragmaOptions">Optional pragma and retry settings.</param>
    internal void UseConnectionString(string connectionString, SqlitePragmaOptions? pragmaOptions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ConnectionFactory = new SqliteConnectionFactory(connectionString, pragmaOptions);
        OwnsConnectionFactory = true;
    }

    /// <summary>
    ///     Creates a module-owned <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> from explicit connection options.
    /// </summary>
    /// <param name="options">The SQLite connection and pragma options.</param>
    internal void UseConnectionOptions(SqliteConnectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ConnectionFactory = new SqliteConnectionFactory(options);
        OwnsConnectionFactory = true;
    }

    /// <summary>
    ///     Creates a module-owned <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> around a caller-supplied open connection.
    /// </summary>
    /// <param name="connection">The caller-supplied open SQLite connection.</param>
    /// <param name="pragmaOptions">Optional pragma and retry settings.</param>
    internal void UseExistingConnection(SqliteConnection connection, SqlitePragmaOptions? pragmaOptions)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ConnectionFactory = new SqliteConnectionFactory(new SqliteConnectionOptions
        {
            ExistingConnection = connection,
            PragmaOptions = pragmaOptions ?? new SqlitePragmaOptions()
        });
        OwnsConnectionFactory = true;
    }
}
