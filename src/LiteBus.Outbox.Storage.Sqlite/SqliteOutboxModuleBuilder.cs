using System;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Outbox.Storage.Sqlite;

/// <summary>
///     Configures the SQLite outbox store module.
/// </summary>
/// <example>
///     Publish order events from an orders database:
///     <code>
///         var builder = new SqliteOutboxModuleBuilder();
///         builder.UseConnectionString("Data Source=orders.db");
///     </code>
/// </example>
public sealed class SqliteOutboxModuleBuilder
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
    ///     Gets the store options applied when the module builds.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="SqliteOutboxStoreOptions" /> instance.
    /// </value>
    public SqliteOutboxStoreOptions Options { get; private set; } = new();

    /// <summary>
    ///     Gets a value indicating whether <see cref="SqliteOutboxSchemaInitializer" /> is registered.
    /// </summary>
    public bool EnableSchemaInitialization { get; private set; } = true;

    /// <summary>
    ///     Gets a value indicating whether scoped <see cref="LiteBus.Outbox.Abstractions.ITransactionalOutbox" /> is
    ///     registered through the ambient SQLite transaction provider.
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
    ///     Disables registration of outbox schema initialization startup work.
    /// </summary>
    /// <returns>The current builder, so registrations can be chained.</returns>
    public SqliteOutboxModuleBuilder DisableSchemaInitialization()
    {
        EnableSchemaInitialization = false;
        return this;
    }

    /// <summary>
    ///     Sets an existing SQLite connection factory used by the store.
    /// </summary>
    /// <param name="connectionFactory">A connection factory owned by the application.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="connectionFactory" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>
    ///     The application retains ownership of factories supplied through this method. The outbox module does not
    ///     dispose them when the container is disposed.
    /// </remarks>
    public SqliteOutboxModuleBuilder UseConnectionFactory(SqliteConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        ConnectionFactory = connectionFactory;
        OwnsConnectionFactory = false;
        return this;
    }

    /// <summary>
    ///     Creates a SQLite connection factory from a connection string and uses it for the outbox store.
    /// </summary>
    /// <param name="connectionString">A SQLite connection string, for example <c>Data Source=orders.db</c>.</param>
    /// <param name="pragmaOptions">Optional pragma and concurrency retry settings.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="ArgumentException">
    ///     <paramref name="connectionString" /> is null, empty, or whitespace.
    /// </exception>
    public SqliteOutboxModuleBuilder UseConnectionString(
        string connectionString,
        SqlitePragmaOptions? pragmaOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        ConnectionFactory = new SqliteConnectionFactory(connectionString, pragmaOptions);
        OwnsConnectionFactory = true;
        return this;
    }

    /// <summary>
    ///     Uses an existing caller-owned <see cref="SqliteConnection" /> for the outbox store.
    /// </summary>
    /// <remarks>
    ///     The module owns the factory created around the connection and disposes that factory when the module is
    ///     disposed. Disposing the factory does not dispose the supplied connection, which remains owned by the caller.
    /// </remarks>
    /// <param name="connection">The open SQLite connection owned by the caller.</param>
    /// <param name="pragmaOptions">Optional pragma and concurrency retry settings.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection" /> is <see langword="null" />.</exception>
    public SqliteOutboxModuleBuilder UseConnection(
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
    ///     Replaces the SQLite store options.
    /// </summary>
    /// <param name="options">The store options.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public SqliteOutboxModuleBuilder UseOptions(SqliteOutboxStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        Options = options;
        return this;
    }

    /// <summary>
    ///     Enables automatic outbox schema creation or validation when the generic host starts.
    /// </summary>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <remarks>
    ///     Schema bootstrap runs through <see cref="SqliteOutboxSchemaInitializer" /> when
    ///     <see cref="EnableSchemaInitialization" /> is enabled.
    /// </remarks>
    public SqliteOutboxModuleBuilder EnsureSchemaCreationOnStartup()
    {
        Options = Options with { EnsureSchemaCreationOnStartup = true };
        return this;
    }

    /// <summary>
    ///     Registers scoped <see cref="LiteBus.Outbox.Abstractions.ITransactionalOutbox" /> resolved through
    ///     <see cref="ISqliteTransactionProvider" /> when the application supplies one in the current scope.
    /// </summary>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <remarks>
    ///     The ambient transaction mode follows the shared SQLite defaults. Call
    ///     <see cref="EnableAmbientTransactionProvider(SqliteTransactionalWriteMode)" /> to name an explicit mode
    ///     that wins over the shared one.
    /// </remarks>
    public SqliteOutboxModuleBuilder EnableAmbientTransactionProvider()
    {
        EnableAmbientTransactionProviderRegistration = true;
        return this;
    }

    /// <summary>
    ///     Registers scoped <see cref="LiteBus.Outbox.Abstractions.ITransactionalOutbox" /> resolved through
    ///     <see cref="ISqliteTransactionProvider" /> when the application supplies one in the current scope.
    /// </summary>
    /// <param name="mode">
    ///     Controls behavior when no ambient transaction is active. Defaults to
    ///     <see cref="SqliteTransactionalWriteMode.RequireActiveTransaction" />.
    /// </param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    public SqliteOutboxModuleBuilder EnableAmbientTransactionProvider(
        SqliteTransactionalWriteMode mode = SqliteTransactionalWriteMode.RequireActiveTransaction)
    {
        EnableAmbientTransactionProviderRegistration = true;
        TransactionalWriteMode = mode;
        AmbientTransactionModeConfigured = true;
        return this;
    }
}
