using System;
using LiteBus.Saga.Abstractions;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Saga.Storage.Sqlite;

/// <summary>
///     Connection, options, and ambient-transaction settings for SQLite saga storage.
/// </summary>
/// <example>
///     Point saga storage at a database file and keep default options:
///     <code>
///         builder.UseConnectionString("Data Source=orders.db");
///     </code>
/// </example>
public sealed class SqliteSagaModuleBuilder
{
    /// <summary>
    ///     Configured connection factory, or <see langword="null" /> before a <c>Use*</c> method runs.
    /// </summary>
    internal SqliteConnectionFactory? ConnectionFactory { get; private set; }

    /// <summary>
    ///     Whether this builder created the connection factory and owns its disposal.
    /// </summary>
    internal bool OwnsConnectionFactory { get; private set; }

    /// <summary>
    ///     Saga table and schema startup options.
    /// </summary>
    public SqliteSagaStoreOptions Options { get; private set; } = new();

    /// <summary>
    ///     Whether a scoped saga store resolved through the ambient transaction provider is registered.
    /// </summary>
    public bool EnableAmbientTransactionProviderRegistration { get; private set; }

    /// <summary>
    ///     Transactional write mode used when ambient registration is enabled.
    /// </summary>
    public SqliteTransactionalWriteMode TransactionalWriteMode { get; private set; } = SqliteTransactionalWriteMode.RequireActiveTransaction;

    /// <summary>
    ///     Whether the caller named an explicit ambient transaction mode through
    ///     <see cref="EnableAmbientTransactionProvider(SqliteTransactionalWriteMode)" />.
    /// </summary>
    internal bool AmbientTransactionModeConfigured { get; private set; }

    /// <summary>
    ///     Whether schema initialization stays registered.
    /// </summary>
    internal bool IsSchemaInitializationEnabled { get; private set; } = true;

    /// <summary>
    ///     Uses an existing <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> without taking ownership of its disposal.
    /// </summary>
    /// <param name="connectionFactory">Factory the saga store uses. The caller keeps disposal ownership.</param>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connectionFactory" /> is <see langword="null" />.</exception>
    public SqliteSagaModuleBuilder UseConnectionFactory(SqliteConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ConnectionFactory = connectionFactory;
        OwnsConnectionFactory = false;
        return this;
    }

    /// <summary>
    ///     Creates a <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> from a SQLite connection string.
    /// </summary>
    /// <param name="connectionString">Connection string for the saga database file.</param>
    /// <param name="pragmaOptions">Pragma and retry settings. <see langword="null" /> uses defaults.</param>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentException"><paramref name="connectionString" /> is null or whitespace.</exception>
    public SqliteSagaModuleBuilder UseConnectionString(string connectionString, SqlitePragmaOptions? pragmaOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ConnectionFactory = new SqliteConnectionFactory(connectionString, pragmaOptions);
        OwnsConnectionFactory = true;
        return this;
    }

    /// <summary>
    ///     Creates a <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> wrapping an existing caller-owned
    ///     <see cref="SqliteConnection" />.
    /// </summary>
    /// <param name="connection">Open connection the saga store shares. The wrapper owns no connection disposal.</param>
    /// <param name="pragmaOptions">Pragma and retry settings. <see langword="null" /> uses defaults.</param>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection" /> is <see langword="null" />.</exception>
    public SqliteSagaModuleBuilder UseConnection(SqliteConnection connection, SqlitePragmaOptions? pragmaOptions = null)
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
    ///     Creates a <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> from explicit connection options.
    /// </summary>
    /// <param name="options">Connection string or existing connection plus pragma settings.</param>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public SqliteSagaModuleBuilder UseConnectionOptions(SqliteConnectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ConnectionFactory = new SqliteConnectionFactory(options);
        OwnsConnectionFactory = true;
        return this;
    }

    /// <summary>
    ///     Replaces the default saga store options.
    /// </summary>
    /// <param name="options">Saga table name and schema startup options.</param>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public SqliteSagaModuleBuilder UseOptions(SqliteSagaStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        return this;
    }

    /// <summary>
    ///     Enables automatic saga schema creation or upgrade when the generic host starts.
    /// </summary>
    /// <returns>The same builder, for chaining.</returns>
    public SqliteSagaModuleBuilder EnsureSchemaCreationOnStartup()
    {
        Options = Options with { EnsureSchemaCreationOnStartup = true };
        return this;
    }

    /// <summary>
    ///     Disables automatic schema initialization on host startup.
    /// </summary>
    /// <returns>The same builder, for chaining.</returns>
    public SqliteSagaModuleBuilder DisableSchemaInitialization()
    {
        IsSchemaInitializationEnabled = false;
        return this;
    }

    /// <summary>
    ///     Registers a scoped <see cref="SqliteTransactionalSagaStore" /> resolved through
    ///     <see cref="ISqliteTransactionProvider" /> when the application supplies one in the current scope, so saga
    ///     mutations commit atomically with outbox and inbox rows in the same unit of work.
    /// </summary>
    /// <returns>The same builder, for chaining.</returns>
    /// <remarks>
    ///     The ambient transaction mode follows the shared SQLite defaults. Call
    ///     <see cref="EnableAmbientTransactionProvider(SqliteTransactionalWriteMode)" /> to name an explicit mode
    ///     that wins over the shared one. The singleton <see cref="ISagaStore" /> used by the dispatch hook is
    ///     unchanged.
    /// </remarks>
    public SqliteSagaModuleBuilder EnableAmbientTransactionProvider()
    {
        EnableAmbientTransactionProviderRegistration = true;
        return this;
    }

    /// <summary>
    ///     Registers a scoped <see cref="SqliteTransactionalSagaStore" /> resolved through
    ///     <see cref="ISqliteTransactionProvider" /> when the application supplies one in the current scope, so saga
    ///     mutations commit atomically with outbox and inbox rows in the same unit of work.
    /// </summary>
    /// <param name="mode">
    ///     Controls behavior when no ambient transaction is active. Defaults to
    ///     <see cref="SqliteTransactionalWriteMode.RequireActiveTransaction" />.
    /// </param>
    /// <returns>The same builder, for chaining.</returns>
    public SqliteSagaModuleBuilder EnableAmbientTransactionProvider(
        SqliteTransactionalWriteMode mode = SqliteTransactionalWriteMode.RequireActiveTransaction)
    {
        EnableAmbientTransactionProviderRegistration = true;
        TransactionalWriteMode = mode;
        AmbientTransactionModeConfigured = true;
        return this;
    }
}
