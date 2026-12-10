using System;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     Configures the SQLite audit store module.
/// </summary>
/// <remarks>
///     Reached through <c>AuditingModuleBuilder.UseSqliteStore</c>: the application passes a configuration action
///     with the store choice, and the action runs when the module builds. That extension records the store types
///     and registers <see cref="SqliteAuditModule" /> as a child of the auditing module; the connection factory and
///     the table options live here.
/// </remarks>
/// <example>
///     <code><![CDATA[
/// registry.AddAuditing(auditing => auditing
///     .UseSqliteStore(sqlite => sqlite
///         .UseConnectionString("Data Source=audit.db"))
///     .UseHashChain(chain => chain
///         .CheckpointStaleAfter(TimeSpan.FromDays(1))));
/// ]]></code>
/// </example>
public sealed class SqliteAuditModuleBuilder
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
    ///     Gets the audit store options.
    /// </summary>
    public SqliteAuditStoreOptions Options { get; private set; } = new();

    /// <summary>
    ///     Gets a value indicating whether schema initialization is registered.
    /// </summary>
    internal bool IsSchemaInitializationEnabled { get; private set; } = true;

    /// <summary>
    ///     Uses an existing <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> without taking ownership of its disposal.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connectionFactory" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     Use this overload when the application already builds and disposes a <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" />.
    ///     The audit module does not dispose connection factories supplied through this method. When several LiteBus
    ///     SQLite stores share one database, create one factory and pass it to every store with this method.
    /// </remarks>
    public SqliteAuditModuleBuilder UseConnectionFactory(SqliteConnectionFactory connectionFactory)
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
    /// <exception cref="ArgumentException"><paramref name="connectionString" /> is null, empty, or whitespace.</exception>
    /// <remarks>
    ///     The module registers the created <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> with the dependency injection
    ///     container so it is disposed on application shutdown.
    /// </remarks>
    public SqliteAuditModuleBuilder UseConnectionString(
        string connectionString,
        SqlitePragmaOptions? pragmaOptions = null)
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
    /// <exception cref="ArgumentNullException"><paramref name="connection" /> is <see langword="null" />.</exception>
    public SqliteAuditModuleBuilder UseConnection(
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
    ///     Creates a <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> from explicit connection options.
    /// </summary>
    /// <param name="options">The SQLite connection options.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public SqliteAuditModuleBuilder UseConnectionOptions(SqliteConnectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ConnectionFactory = new SqliteConnectionFactory(options);
        OwnsConnectionFactory = true;
        return this;
    }

    /// <summary>
    ///     Replaces the default audit store options.
    /// </summary>
    /// <param name="options">The audit store options.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public SqliteAuditModuleBuilder UseOptions(SqliteAuditStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        return this;
    }

    /// <summary>
    ///     Configures whether append-only <c>BEFORE UPDATE</c> and <c>BEFORE DELETE</c> triggers are installed on the
    ///     audit records table during schema creation.
    /// </summary>
    /// <param name="enabled">
    ///     <see langword="true" /> to install append-only triggers; otherwise, <see langword="false" />.
    /// </param>
    /// <returns>The current builder.</returns>
    public SqliteAuditModuleBuilder EnableAppendOnlyTriggers(bool enabled = true)
    {
        Options = Options with { EnableAppendOnlyTriggers = enabled };
        return this;
    }

    /// <summary>
    ///     Enables automatic audit schema creation on host startup.
    /// </summary>
    /// <returns>The current builder.</returns>
    public SqliteAuditModuleBuilder EnsureSchemaCreationOnStartup()
    {
        Options = Options with { EnsureSchemaCreationOnStartup = true };
        return this;
    }

    /// <summary>
    ///     Disables automatic schema initialization on host startup.
    /// </summary>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     Use this when an external migration pipeline owns the audit tables. The tables must still exist before the
    ///     first audit record is written, or the write fails.
    /// </remarks>
    public SqliteAuditModuleBuilder DisableSchemaInitialization()
    {
        IsSchemaInitializationEnabled = false;
        return this;
    }
}
