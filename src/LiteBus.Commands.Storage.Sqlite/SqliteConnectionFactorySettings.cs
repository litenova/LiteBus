using System;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Captures a configured <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> and its ownership state for SQLite module builders.
/// </summary>
internal sealed class SqliteConnectionFactorySettings
{
    internal SqliteConnectionFactory? ConnectionFactory { get; private set; }

    internal bool OwnsConnectionFactory { get; private set; }

    internal void UseConnectionFactory(SqliteConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ConnectionFactory = connectionFactory;
        OwnsConnectionFactory = false;
    }

    internal void UseConnectionString(string connectionString, SqlitePragmaOptions? pragmaOptions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ConnectionFactory = new SqliteConnectionFactory(connectionString, pragmaOptions);
        OwnsConnectionFactory = true;
    }

    internal void UseConnectionOptions(SqliteConnectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ConnectionFactory = new SqliteConnectionFactory(options);
        OwnsConnectionFactory = true;
    }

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
