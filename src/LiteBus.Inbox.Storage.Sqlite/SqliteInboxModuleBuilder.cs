using System;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Inbox.Storage.Sqlite;

/// <summary>
///     Configures the SQLite inbox store module.
/// </summary>
/// <example>
///     Register with a connection string when the module should own the created connection factory:
///     <code>
/// liteBus.AddInboxModule(inbox =>
/// {
///     inbox.UseSqliteStorage(sqlite =>
///     {
///         sqlite.UseConnectionString("Data Source=inbox.db");
///         sqlite.EnsureSchemaCreationOnStartup();
///     });
/// });
///     </code>
/// </example>
public sealed class SqliteInboxModuleBuilder
{
    /// <summary>
    ///     Gets the SQLite connection factory used by the store.
    /// </summary>
    public SqliteConnectionFactory? ConnectionFactory { get; private set; }

    /// <summary>
    ///     Gets a value indicating whether this builder created the connection factory and the module should register it
    ///     for container disposal.
    /// </summary>
    internal bool OwnsConnectionFactory { get; private set; }

    /// <summary>
    ///     Gets the SQLite store options.
    /// </summary>
    public SqliteInboxStoreOptions Options { get; private set; } = new();

    /// <summary>
    ///     Gets a value indicating whether <see cref="SqliteInboxSchemaInitializer" /> is registered.
    /// </summary>
    public bool EnableSchemaInitialization { get; private set; } = true;

    /// <summary>
    ///     Gets a value indicating whether scoped <see cref="LiteBus.Inbox.Abstractions.ITransactionalInbox" /> is
    ///     registered through the ambient SQLite transaction provider.
    /// </summary>
    public bool EnableAmbientTransactionProviderRegistration { get; private set; }

    /// <summary>
    ///     Gets the transactional write mode used when ambient registration is enabled.
    /// </summary>
    public SqliteTransactionalWriteMode TransactionalWriteMode { get; private set; } =
        SqliteTransactionalWriteMode.RequireActiveTransaction;

    /// <summary>
    ///     Gets a value indicating whether the caller named an explicit ambient transaction mode through
    ///     <see cref="EnableAmbientTransactionProvider(SqliteTransactionalWriteMode)" />.
    /// </summary>
    internal bool AmbientTransactionModeConfigured { get; private set; }

    /// <summary>
    ///     Disables registration of inbox schema initialization startup task work.
    /// </summary>
    /// <returns>The current builder.</returns>
    public SqliteInboxModuleBuilder DisableSchemaInitialization()
    {
        EnableSchemaInitialization = false;
        return this;
    }

    /// <summary>
    ///     Sets an existing SQLite connection factory used by the store.
    /// </summary>
    /// <param name="connectionFactory">A connection factory owned by the application.</param>
    /// <returns>The current builder.</returns>
    public SqliteInboxModuleBuilder UseConnectionFactory(SqliteConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ConnectionFactory = connectionFactory;
        OwnsConnectionFactory = false;
        return this;
    }

    /// <summary>
    ///     Creates a SQLite connection factory from a connection string and uses it for the inbox store.
    /// </summary>
    /// <param name="connectionString">A SQLite connection string, for example <c>Data Source=litebus.db</c>.</param>
    /// <param name="pragmaOptions">Optional pragma and retry settings.</param>
    /// <returns>The current builder.</returns>
    public SqliteInboxModuleBuilder UseConnectionString(string connectionString, SqlitePragmaOptions? pragmaOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ConnectionFactory = new SqliteConnectionFactory(connectionString, pragmaOptions);
        OwnsConnectionFactory = true;
        return this;
    }

    /// <summary>
    ///     Configures the store to reuse an existing caller-owned SQLite connection.
    /// </summary>
    /// <param name="connection">An existing SQLite connection owned by the caller.</param>
    /// <param name="pragmaOptions">Optional pragma and retry settings.</param>
    /// <returns>The current builder.</returns>
    public SqliteInboxModuleBuilder UseExistingConnection(SqliteConnection connection, SqlitePragmaOptions? pragmaOptions = null)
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
    ///     Replaces the SQLite store options.
    /// </summary>
    /// <param name="options">The store options.</param>
    /// <returns>The current builder.</returns>
    public SqliteInboxModuleBuilder UseOptions(SqliteInboxStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        return this;
    }

    /// <summary>
    ///     Enables automatic inbox schema creation or upgrade when the generic host starts.
    /// </summary>
    /// <returns>The current builder.</returns>
    public SqliteInboxModuleBuilder EnsureSchemaCreationOnStartup()
    {
        Options = Options with { EnsureSchemaCreationOnStartup = true };
        return this;
    }

    /// <summary>
    ///     Registers scoped <see cref="LiteBus.Inbox.Abstractions.ITransactionalInbox" /> resolved through
    ///     <see cref="ISqliteTransactionProvider" /> when the application supplies one in the current scope.
    /// </summary>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     The ambient transaction mode follows the shared SQLite defaults. Call
    ///     <see cref="EnableAmbientTransactionProvider(SqliteTransactionalWriteMode)" /> to name an explicit mode
    ///     that wins over the shared one.
    /// </remarks>
    public SqliteInboxModuleBuilder EnableAmbientTransactionProvider()
    {
        EnableAmbientTransactionProviderRegistration = true;
        return this;
    }

    /// <summary>
    ///     Registers scoped <see cref="LiteBus.Inbox.Abstractions.ITransactionalInbox" /> resolved through
    ///     <see cref="ISqliteTransactionProvider" /> when the application supplies one in the current scope.
    /// </summary>
    /// <param name="mode">
    ///     Controls behavior when no ambient transaction is active. Defaults to
    ///     <see cref="SqliteTransactionalWriteMode.RequireActiveTransaction" />.
    /// </param>
    /// <returns>The current builder.</returns>
    public SqliteInboxModuleBuilder EnableAmbientTransactionProvider(
        SqliteTransactionalWriteMode mode = SqliteTransactionalWriteMode.RequireActiveTransaction)
    {
        EnableAmbientTransactionProviderRegistration = true;
        TransactionalWriteMode = mode;
        AmbientTransactionModeConfigured = true;
        return this;
    }
}
