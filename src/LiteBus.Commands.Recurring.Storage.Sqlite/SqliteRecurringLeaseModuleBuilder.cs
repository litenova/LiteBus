using System;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Configures the SQLite recurring command lease module.
/// </summary>
/// <example>
///     Point the recurring lease at an orders database:
///     <code>
///         var builder = new SqliteRecurringLeaseModuleBuilder();
///         builder.UseConnectionString("Data Source=orders.db");
///     </code>
/// </example>
public sealed class SqliteRecurringLeaseModuleBuilder
{
    /// <summary>
    ///     Gets the configured SQLite connection factory.
    /// </summary>
    internal SqliteConnectionFactory? ConnectionFactory { get; private set; }

    /// <summary>
    ///     Gets a value indicating whether this builder created the connection factory and owns disposal.
    /// </summary>
    internal bool OwnsConnectionFactory { get; private set; }

    /// <summary>
    ///     Gets the lease table, timing, and schema options for the module.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="SqliteRecurringLeaseOptions" /> instance.
    /// </value>
    public SqliteRecurringLeaseOptions Options { get; private set; } = new();

    /// <summary>
    ///     Gets a value indicating whether schema initialization is registered.
    /// </summary>
    internal bool IsSchemaInitializationEnabled { get; private set; } = true;

    /// <summary>
    ///     Uses an existing application-owned <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" />.
    /// </summary>
    /// <param name="connectionFactory">The application-owned SQLite connection factory. The module does not dispose factories supplied through this method.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connectionFactory" /> is <see langword="null" />.</exception>
    public SqliteRecurringLeaseModuleBuilder UseConnectionFactory(SqliteConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ConnectionFactory = connectionFactory;
        OwnsConnectionFactory = false;
        return this;
    }

    /// <summary>
    ///     Creates a <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> from a SQLite connection string.
    /// </summary>
    /// <param name="connectionString">The SQLite connection string for the lease and occurrence tables.</param>
    /// <param name="pragmaOptions">Optional SQLite pragma and retry settings.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="ArgumentException"><paramref name="connectionString" /> is null, empty, or whitespace.</exception>
    public SqliteRecurringLeaseModuleBuilder UseConnectionString(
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
    /// <param name="options">The SQLite connection and pragma options for the lease and occurrence tables.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public SqliteRecurringLeaseModuleBuilder UseConnectionOptions(SqliteConnectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ConnectionFactory = new SqliteConnectionFactory(options);
        OwnsConnectionFactory = true;
        return this;
    }

    /// <summary>
    ///     Creates a <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> around an existing open SQLite connection.
    /// </summary>
    /// <remarks>
    ///     The module owns the factory created around the connection and disposes that factory when the module is
    ///     disposed. Disposing the factory does not dispose the supplied connection, which remains owned by the caller.
    /// </remarks>
    /// <param name="connection">The open SQLite connection supplied by the caller, which remains caller-owned.</param>
    /// <param name="pragmaOptions">Optional SQLite pragma and retry settings.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection" /> is <see langword="null" />.</exception>
    public SqliteRecurringLeaseModuleBuilder UseExistingConnection(
        SqliteConnection connection,
        SqlitePragmaOptions? pragmaOptions = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ConnectionFactory = new SqliteConnectionFactory(new SqliteConnectionOptions
        {
            ExistingConnection = connection,
            PragmaOptions = pragmaOptions ?? new SqlitePragmaOptions()
        });
        OwnsConnectionFactory = true;
        return this;
    }

    /// <summary>
    ///     Replaces the default recurring lease options.
    /// </summary>
    /// <param name="options">The recurring lease options.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public SqliteRecurringLeaseModuleBuilder UseOptions(SqliteRecurringLeaseOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        return this;
    }

    /// <summary>
    ///     Disables automatic schema initialization on host startup.
    /// </summary>
    /// <returns>The current builder, so registrations can be chained.</returns>
    public SqliteRecurringLeaseModuleBuilder DisableSchemaInitialization()
    {
        IsSchemaInitializationEnabled = false;
        return this;
    }
}
