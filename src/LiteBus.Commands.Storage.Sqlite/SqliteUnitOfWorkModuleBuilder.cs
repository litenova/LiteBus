using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Configures the SQLite unit-of-work module.
/// </summary>
public sealed class SqliteUnitOfWorkModuleBuilder
{
    /// <summary>
    ///     Holds the configured connection factory and ownership metadata.
    /// </summary>
    private readonly SqliteConnectionFactorySettings _connectionSettings = new();

    /// <summary>
    ///     Gets the configured SQLite connection factory, or <see langword="null" /> to resolve from DI.
    /// </summary>
    internal SqliteConnectionFactory? ConnectionFactory => _connectionSettings.ConnectionFactory;

    /// <summary>
    ///     Gets a value indicating whether this builder created the connection factory and owns disposal.
    /// </summary>
    internal bool OwnsConnectionFactory => _connectionSettings.OwnsConnectionFactory;

    /// <summary>
    ///     Uses an existing application-owned <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" />.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <returns>The current builder.</returns>
    public SqliteUnitOfWorkModuleBuilder UseConnectionFactory(SqliteConnectionFactory connectionFactory)
    {
        _connectionSettings.UseConnectionFactory(connectionFactory);
        return this;
    }

    /// <summary>
    ///     Creates a <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> from a SQLite connection string.
    /// </summary>
    /// <param name="connectionString">The SQLite connection string.</param>
    /// <param name="pragmaOptions">Optional SQLite pragma and retry settings.</param>
    /// <returns>The current builder.</returns>
    public SqliteUnitOfWorkModuleBuilder UseConnectionString(
        string connectionString,
        SqlitePragmaOptions? pragmaOptions = null)
    {
        _connectionSettings.UseConnectionString(connectionString, pragmaOptions);
        return this;
    }

    /// <summary>
    ///     Creates a <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> from explicit connection options.
    /// </summary>
    /// <param name="options">The SQLite connection and pragma options.</param>
    /// <returns>The current builder.</returns>
    public SqliteUnitOfWorkModuleBuilder UseConnectionOptions(SqliteConnectionOptions options)
    {
        _connectionSettings.UseConnectionOptions(options);
        return this;
    }

    /// <summary>
    ///     Creates a <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> around an existing open SQLite connection.
    /// </summary>
    /// <param name="connection">The open SQLite connection borrowed without taking ownership.</param>
    /// <param name="pragmaOptions">Optional SQLite pragma and retry settings.</param>
    /// <returns>The current builder.</returns>
    public SqliteUnitOfWorkModuleBuilder UseExistingConnection(
        SqliteConnection connection,
        SqlitePragmaOptions? pragmaOptions = null)
    {
        _connectionSettings.UseExistingConnection(connection, pragmaOptions);
        return this;
    }
}
