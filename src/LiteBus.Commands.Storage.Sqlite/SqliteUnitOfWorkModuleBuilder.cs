using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Configures the SQLite unit-of-work module.
/// </summary>
/// <example>
///     Run an order unit of work against an orders database:
///     <code>
///         var builder = new SqliteUnitOfWorkModuleBuilder();
///         builder.UseConnectionString("Data Source=orders.db");
///     </code>
/// </example>
public sealed class SqliteUnitOfWorkModuleBuilder
{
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
    /// <param name="connectionFactory">The application-owned SQLite connection factory.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="System.ArgumentNullException">
    ///     <paramref name="connectionFactory" /> is <see langword="null" />.
    /// </exception>
    public SqliteUnitOfWorkModuleBuilder UseConnectionFactory(SqliteConnectionFactory connectionFactory)
    {
        _connectionSettings.UseConnectionFactory(connectionFactory);
        return this;
    }

    /// <summary>
    ///     Creates a <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> from a SQLite connection string.
    /// </summary>
    /// <param name="connectionString">The SQLite connection string for the unit-of-work database.</param>
    /// <param name="pragmaOptions">Optional SQLite pragma and retry settings.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="System.ArgumentException">
    ///     <paramref name="connectionString" /> is null, empty, or whitespace.
    /// </exception>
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
    /// <param name="options">The SQLite connection and pragma options for the unit-of-work database.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="System.ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public SqliteUnitOfWorkModuleBuilder UseConnectionOptions(SqliteConnectionOptions options)
    {
        _connectionSettings.UseConnectionOptions(options);
        return this;
    }

    /// <summary>
    ///     Creates a <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> around an existing open SQLite connection.
    /// </summary>
    /// <remarks>
    ///     The module owns the factory created around the connection and disposes that factory when the module is
    ///     disposed. Disposing the factory does not dispose the supplied connection, which remains owned by the caller.
    /// </remarks>
    /// <param name="connection">The open SQLite connection borrowed without taking ownership.</param>
    /// <param name="pragmaOptions">Optional SQLite pragma and retry settings.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="System.ArgumentNullException">
    ///     <paramref name="connection" /> is <see langword="null" />.
    /// </exception>
    public SqliteUnitOfWorkModuleBuilder UseExistingConnection(
        SqliteConnection connection,
        SqlitePragmaOptions? pragmaOptions = null)
    {
        _connectionSettings.UseExistingConnection(connection, pragmaOptions);
        return this;
    }
}
