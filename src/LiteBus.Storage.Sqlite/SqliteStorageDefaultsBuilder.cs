using System;
using LiteBus.Storage.Sqlite.Exceptions;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Shared connection, schema startup, and ambient transaction defaults for SQLite storage bridges.
/// </summary>
/// <example>
///     Share one database file across the outbox, inbox, and saga bridges:
///     <code>
///         liteBus.UseSqliteDefaults(builder => builder.UseConnectionString("Data Source=orders.db"));
///     </code>
/// </example>
public sealed class SqliteStorageDefaultsBuilder
{
    /// <summary>
    ///     Shared connection factory, or <see langword="null" /> before a <c>Use*</c> method runs.
    /// </summary>
    public SqliteConnectionFactory? ConnectionFactory { get; private set; }

    /// <summary>
    ///     Whether the defaults module disposes <see cref="ConnectionFactory" /> on shutdown.
    /// </summary>
    internal bool OwnsConnectionFactory { get; private set; }

    /// <summary>
    ///     Whether bridges that did not disable schema initialization register their schema initializers.
    /// </summary>
    public bool EnableSchemaInitialization { get; private set; } = true;

    /// <summary>
    ///     Ambient transaction mode a bridge adopts when it enables ambient registration without naming another mode.
    /// </summary>
    public SqliteTransactionalWriteMode AmbientTransactionMode { get; private set; } =
        SqliteTransactionalWriteMode.RequireActiveTransaction;

    /// <summary>
    ///     Uses an existing SQLite connection factory without taking ownership of its disposal.
    /// </summary>
    /// <param name="connectionFactory">The shared SQLite connection factory.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connectionFactory" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     Use this overload when the application already builds and disposes a
    ///     <see cref="SqliteConnectionFactory" />. The defaults module never disposes factories supplied through
    ///     this method.
    /// </remarks>
    public SqliteStorageDefaultsBuilder UseConnectionFactory(SqliteConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        ConnectionFactory = connectionFactory;
        OwnsConnectionFactory = false;
        return this;
    }

    /// <summary>
    ///     Creates a shared SQLite connection factory from a connection string.
    /// </summary>
    /// <param name="connectionString">A SQLite connection string, for example <c>Data Source=orders.db</c>.</param>
    /// <param name="pragmaOptions">Optional pragma and concurrency retry settings.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentException"><paramref name="connectionString" /> is null or whitespace.</exception>
    public SqliteStorageDefaultsBuilder UseConnectionString(
        string connectionString,
        SqlitePragmaOptions? pragmaOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        ConnectionFactory = new SqliteConnectionFactory(connectionString, pragmaOptions);
        OwnsConnectionFactory = true;
        return this;
    }

    /// <summary>
    ///     Creates a shared SQLite connection factory wrapping an existing caller-owned
    ///     <see cref="SqliteConnection" />.
    /// </summary>
    /// <param name="connection">The open SQLite connection owned by the caller.</param>
    /// <param name="pragmaOptions">Optional pragma and concurrency retry settings.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection" /> is <see langword="null" />.</exception>
    public SqliteStorageDefaultsBuilder UseConnection(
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
    ///     Creates a shared SQLite connection factory from explicit connection options.
    /// </summary>
    /// <param name="options">The SQLite connection and pragma options.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public SqliteStorageDefaultsBuilder UseConnectionOptions(SqliteConnectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        ConnectionFactory = new SqliteConnectionFactory(options);
        OwnsConnectionFactory = true;
        return this;
    }

    /// <summary>
    ///     Stops every SQLite storage bridge from registering schema initialization startup work.
    /// </summary>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     Use this when an external migration pipeline owns the SQLite tables. A bridge that disabled schema
    ///     initialization on its own builder stays disabled; this policy only narrows, never widens.
    /// </remarks>
    public SqliteStorageDefaultsBuilder DisableSchemaInitialization()
    {
        EnableSchemaInitialization = false;
        return this;
    }

    /// <summary>
    ///     Sets the ambient transaction mode bridges adopt when they enable ambient registration without naming
    ///     a different mode.
    /// </summary>
    /// <param name="mode">The shared ambient transaction mode.</param>
    /// <returns>The current builder.</returns>
    public SqliteStorageDefaultsBuilder UseAmbientTransactionMode(SqliteTransactionalWriteMode mode)
    {
        AmbientTransactionMode = mode;
        return this;
    }

    /// <summary>
    ///     Builds the immutable shared defaults snapshot the module registers.
    /// </summary>
    /// <returns>The configured shared SQLite defaults.</returns>
    /// <exception cref="SqliteStorageConfigurationException">No connection factory was configured.</exception>
    internal SqliteStorageDefaults Build()
    {
        if (ConnectionFactory is null)
        {
            throw new SqliteStorageConfigurationException(
                "Shared SQLite defaults need a connection factory. " +
                "Call UseConnectionString(string), UseConnectionFactory(SqliteConnectionFactory), or a sibling overload.");
        }

        return new SqliteStorageDefaults
        {
            ConnectionFactory = ConnectionFactory,
            EnableSchemaInitialization = EnableSchemaInitialization,
            AmbientTransactionMode = AmbientTransactionMode
        };
    }
}
