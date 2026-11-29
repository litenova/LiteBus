using System;
using LiteBus.Outbox.Abstractions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Outbox.Storage.Sqlite;

/// <summary>
///     Registers SQLite outbox storage through <see cref="OutboxModuleBuilder" />.
/// </summary>
public static class OutboxModuleBuilderSqliteExtensions
{
    /// <summary>
    ///     Registers the SQLite outbox store as an outbox child module.
    /// </summary>
    /// <param name="builder">The outbox module builder.</param>
    /// <param name="configure">The SQLite store configuration action.</param>
    /// <returns>The outbox module builder for chaining.</returns>
    public static OutboxModuleBuilder UseSqliteStorage(
        this OutboxModuleBuilder builder,
        Action<SqliteOutboxModuleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        return builder.RegisterStorage(new SqliteOutboxModule(configure));
    }

    /// <summary>
    ///     Registers the SQLite outbox store with a connection string.
    /// </summary>
    /// <param name="builder">The outbox module builder.</param>
    /// <param name="connectionString">The SQLite connection string.</param>
    /// <param name="configure">An optional callback for additional SQLite store configuration.</param>
    /// <returns>The outbox module builder for chaining.</returns>
    public static OutboxModuleBuilder UseSqliteStorage(
        this OutboxModuleBuilder builder,
        string connectionString,
        Action<SqliteOutboxModuleBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        return builder.RegisterStorage(new SqliteOutboxModule(sqlite =>
        {
            sqlite.UseConnectionString(connectionString);
            configure?.Invoke(sqlite);
        }));
    }

    /// <summary>
    ///     Registers the SQLite outbox store with an existing <see cref="SqliteConnectionFactory" />.
    /// </summary>
    /// <param name="builder">The outbox module builder.</param>
    /// <param name="connectionFactory">The existing SQLite connection factory.</param>
    /// <param name="configure">An optional callback for additional SQLite store configuration.</param>
    /// <returns>The outbox module builder for chaining.</returns>
    public static OutboxModuleBuilder UseSqliteStorage(
        this OutboxModuleBuilder builder,
        SqliteConnectionFactory connectionFactory,
        Action<SqliteOutboxModuleBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(connectionFactory);

        return builder.RegisterStorage(new SqliteOutboxModule(sqlite =>
        {
            sqlite.UseConnectionFactory(connectionFactory);
            configure?.Invoke(sqlite);
        }));
    }
}
