using System;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Configures the SQLite idempotency storage module.
/// </summary>
/// <example>
///     Claim command idempotency keys in an orders database:
///     <code>
///         var builder = new SqliteIdempotencyModuleBuilder();
///         builder.UseConnectionString("Data Source=orders.db");
///     </code>
/// </example>
public sealed class SqliteIdempotencyModuleBuilder
{
    private readonly SqliteConnectionFactorySettings _connectionSettings = new();

    /// <summary>
    ///     Gets the configured SQLite connection factory.
    /// </summary>
    internal SqliteConnectionFactory? ConnectionFactory => _connectionSettings.ConnectionFactory;

    /// <summary>
    ///     Gets a value indicating whether this builder created the connection factory and owns disposal.
    /// </summary>
    internal bool OwnsConnectionFactory => _connectionSettings.OwnsConnectionFactory;

    /// <summary>
    ///     Gets the idempotency table name and claim timeout options.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="SqliteIdempotencyStoreOptions" /> instance.
    /// </value>
    public SqliteIdempotencyStoreOptions Options { get; private set; } = new();

    /// <summary>
    ///     Gets a value indicating whether schema initialization is registered.
    /// </summary>
    internal bool IsSchemaInitializationEnabled { get; private set; } = true;

    /// <summary>
    ///     Gets a value indicating whether ambient transaction enlistment is enabled for idempotency writes.
    /// </summary>
    internal bool EnableAmbientTransactionProviderRegistration { get; private set; }

    /// <summary>
    ///     Gets the transactional write mode used when ambient transaction enlistment is enabled.
    /// </summary>
    internal SqliteTransactionalWriteMode TransactionalWriteMode { get; private set; } =
        SqliteTransactionalWriteMode.RequireActiveTransaction;

    /// <summary>
    ///     Gets a value indicating whether the caller named an explicit ambient transaction mode through
    ///     <see cref="EnableAmbientTransactionProvider(SqliteTransactionalWriteMode)" />.
    /// </summary>
    internal bool AmbientTransactionModeConfigured { get; private set; }

    /// <summary>
    ///     Uses an existing application-owned <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" />.
    /// </summary>
    /// <param name="connectionFactory">The application-owned SQLite connection factory.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connectionFactory" /> is <see langword="null" />.</exception>
    public SqliteIdempotencyModuleBuilder UseConnectionFactory(SqliteConnectionFactory connectionFactory)
    {
        _connectionSettings.UseConnectionFactory(connectionFactory);
        return this;
    }

    /// <summary>
    ///     Creates a <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> from a SQLite connection string.
    /// </summary>
    /// <param name="connectionString">The SQLite connection string for the idempotency table.</param>
    /// <param name="pragmaOptions">Optional SQLite pragma and retry settings.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="ArgumentException"><paramref name="connectionString" /> is null, empty, or whitespace.</exception>
    public SqliteIdempotencyModuleBuilder UseConnectionString(
        string connectionString,
        SqlitePragmaOptions? pragmaOptions = null)
    {
        _connectionSettings.UseConnectionString(connectionString, pragmaOptions);
        return this;
    }

    /// <summary>
    ///     Creates a <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> from explicit connection options.
    /// </summary>
    /// <param name="options">The SQLite connection and pragma options for the idempotency table.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public SqliteIdempotencyModuleBuilder UseConnectionOptions(SqliteConnectionOptions options)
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
    /// <exception cref="ArgumentNullException"><paramref name="connection" /> is <see langword="null" />.</exception>
    public SqliteIdempotencyModuleBuilder UseExistingConnection(
        SqliteConnection connection,
        SqlitePragmaOptions? pragmaOptions = null)
    {
        _connectionSettings.UseExistingConnection(connection, pragmaOptions);
        return this;
    }

    /// <summary>
    ///     Replaces the default idempotency store options.
    /// </summary>
    /// <param name="options">The idempotency store options.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public SqliteIdempotencyModuleBuilder UseOptions(SqliteIdempotencyStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        return this;
    }

    /// <summary>
    ///     Disables automatic schema initialization on host startup.
    /// </summary>
    /// <returns>The current builder, so registrations can be chained.</returns>
    public SqliteIdempotencyModuleBuilder DisableSchemaInitialization()
    {
        IsSchemaInitializationEnabled = false;
        return this;
    }

    /// <summary>
    ///     Enables ambient transaction enlistment through <see cref="ISqliteTransactionProvider" />, registering the
    ///     scoped <see cref="SqliteTransactionalIdempotencyStore" /> without
    ///     <see cref="LiteBus.Messaging.Abstractions.ISeparatelyCommittedIdempotencyStore" />.
    /// </summary>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <remarks>
    ///     The ambient transaction mode follows the shared SQLite defaults. Call
    ///     <see cref="EnableAmbientTransactionProvider(SqliteTransactionalWriteMode)" /> to name an explicit mode
    ///     that wins over the shared one.
    /// </remarks>
    public SqliteIdempotencyModuleBuilder EnableAmbientTransactionProvider()
    {
        EnableAmbientTransactionProviderRegistration = true;
        return this;
    }

    /// <summary>
    ///     Enables ambient transaction enlistment through <see cref="ISqliteTransactionProvider" />, registering the
    ///     scoped <see cref="SqliteTransactionalIdempotencyStore" /> without
    ///     <see cref="LiteBus.Messaging.Abstractions.ISeparatelyCommittedIdempotencyStore" />.
    /// </summary>
    /// <param name="mode">
    ///     Controls behavior when no ambient SQLite transaction is active. An explicitly named mode wins over the
    ///     shared SQLite defaults. Defaults to <see cref="SqliteTransactionalWriteMode.RequireActiveTransaction" />.
    /// </param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    public SqliteIdempotencyModuleBuilder EnableAmbientTransactionProvider(
        SqliteTransactionalWriteMode mode = SqliteTransactionalWriteMode.RequireActiveTransaction)
    {
        EnableAmbientTransactionProviderRegistration = true;
        TransactionalWriteMode = mode;
        AmbientTransactionModeConfigured = true;
        return this;
    }
}
