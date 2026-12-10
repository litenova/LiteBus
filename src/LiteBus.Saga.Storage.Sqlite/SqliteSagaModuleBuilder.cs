using System;
using LiteBus.Saga.Abstractions;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Saga.Storage.Sqlite;

/// <summary>
///     Configures the SQLite saga storage module.
/// </summary>
public sealed class SqliteSagaModuleBuilder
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
    ///     Gets the saga store options.
    /// </summary>
    public SqliteSagaStoreOptions Options { get; private set; } = new();

    /// <summary>
    ///     Gets a value indicating whether a scoped saga store resolved through the ambient SQLite transaction
    ///     provider is registered.
    /// </summary>
    public bool EnableAmbientTransactionProviderRegistration { get; private set; }

    /// <summary>
    ///     Gets the transactional write mode used when ambient registration is enabled.
    /// </summary>
    public SqliteTransactionalWriteMode TransactionalWriteMode { get; private set; } = SqliteTransactionalWriteMode.RequireActiveTransaction;

    /// <summary>
    ///     Gets a value indicating whether the caller named an explicit ambient transaction mode through
    ///     <see cref="EnableAmbientTransactionProvider(SqliteTransactionalWriteMode)" />.
    /// </summary>
    internal bool AmbientTransactionModeConfigured { get; private set; }

    /// <summary>
    ///     Gets a value indicating whether schema initialization is registered.
    /// </summary>
    internal bool IsSchemaInitializationEnabled { get; private set; } = true;

    /// <summary>
    ///     Uses an existing <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> without taking ownership of its disposal.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <returns>The current builder.</returns>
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
    /// <param name="connectionString">The SQLite connection string.</param>
    /// <param name="pragmaOptions">Optional SQLite pragma and retry settings.</param>
    /// <returns>The current builder.</returns>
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
    /// <param name="connection">The open SQLite connection shared without transferring connection disposal.</param>
    /// <param name="pragmaOptions">Optional SQLite pragma and retry settings.</param>
    /// <returns>The current builder.</returns>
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
    /// <param name="options">The SQLite connection options.</param>
    /// <returns>The current builder.</returns>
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
    /// <param name="options">The saga store options.</param>
    /// <returns>The current builder.</returns>
    public SqliteSagaModuleBuilder UseOptions(SqliteSagaStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        return this;
    }

    /// <summary>
    ///     Enables automatic saga schema creation or upgrade when the generic host starts.
    /// </summary>
    /// <returns>The current builder.</returns>
    public SqliteSagaModuleBuilder EnsureSchemaCreationOnStartup()
    {
        Options = Options with { EnsureSchemaCreationOnStartup = true };
        return this;
    }

    /// <summary>
    ///     Disables automatic schema initialization on host startup.
    /// </summary>
    /// <returns>The current builder.</returns>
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
    /// <returns>The current builder.</returns>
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
    /// <returns>The current builder.</returns>
    public SqliteSagaModuleBuilder EnableAmbientTransactionProvider(
        SqliteTransactionalWriteMode mode = SqliteTransactionalWriteMode.RequireActiveTransaction)
    {
        EnableAmbientTransactionProviderRegistration = true;
        TransactionalWriteMode = mode;
        AmbientTransactionModeConfigured = true;
        return this;
    }
}
