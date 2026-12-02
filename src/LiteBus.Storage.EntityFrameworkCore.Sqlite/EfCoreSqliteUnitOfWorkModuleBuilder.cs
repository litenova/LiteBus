using System;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.EntityFrameworkCore.Sqlite;

/// <summary>
///     Configures the Entity Framework Core SQLite unit-of-work module.
/// </summary>
public sealed class EfCoreSqliteUnitOfWorkModuleBuilder
{
    /// <summary>
    ///     Gets the configured SQLite connection factory, or <see langword="null" /> to resolve from dependency injection.
    /// </summary>
    internal SqliteConnectionFactory? ConnectionFactory { get; private set; }

    /// <summary>
    ///     Gets a value indicating whether this builder created the connection factory and owns disposal.
    /// </summary>
    internal bool OwnsConnectionFactory { get; private set; }

    /// <summary>
    ///     Uses an existing application-owned <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" />.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <returns>The current builder.</returns>
    public EfCoreSqliteUnitOfWorkModuleBuilder UseConnectionFactory(SqliteConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ConnectionFactory = connectionFactory;
        OwnsConnectionFactory = false;
        return this;
    }

    /// <summary>
    ///     Creates a <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> from a SQLite connection string.
    /// </summary>
    /// <param name="connectionString">The SQLite connection string.</param>
    /// <param name="pragmaOptions">Optional SQLite pragma and retry settings.</param>
    /// <returns>The current builder.</returns>
    public EfCoreSqliteUnitOfWorkModuleBuilder UseConnectionString(
        string connectionString,
        SqlitePragmaOptions? pragmaOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ConnectionFactory = new SqliteConnectionFactory(connectionString, pragmaOptions);
        OwnsConnectionFactory = true;
        return this;
    }

    /// <summary>
    ///     Creates a <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> from explicit connection options.
    /// </summary>
    /// <param name="options">The SQLite connection and pragma options.</param>
    /// <returns>The current builder.</returns>
    public EfCoreSqliteUnitOfWorkModuleBuilder UseConnectionOptions(SqliteConnectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ConnectionFactory = new SqliteConnectionFactory(options);
        OwnsConnectionFactory = true;
        return this;
    }

    /// <summary>
    ///     Creates a <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> around an existing open SQLite
    ///     connection.
    /// </summary>
    /// <param name="connection">The open SQLite connection borrowed without taking ownership.</param>
    /// <param name="pragmaOptions">Optional SQLite pragma and retry settings.</param>
    /// <returns>The current builder.</returns>
    public EfCoreSqliteUnitOfWorkModuleBuilder UseExistingConnection(
        SqliteConnection connection,
        SqlitePragmaOptions? pragmaOptions = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ConnectionFactory = new SqliteConnectionFactory(new SqliteConnectionOptions
        {
            ExistingConnection = connection,
            PragmaOptions = pragmaOptions ?? new SqlitePragmaOptions(),
        });
        OwnsConnectionFactory = true;
        return this;
    }
}
