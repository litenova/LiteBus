using System;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Registers the SQLite unit of work and idempotency store through <see cref="CommandModuleBuilder" />.
/// </summary>
public static class CommandModuleBuilderSqliteExtensions
{
    /// <summary>
    ///     Registers <see cref="SqliteUnitOfWork" /> as the command unit of work using a <see cref="SqliteConnectionFactory" />
    ///     already registered in dependency injection.
    /// </summary>
    /// <param name="builder">The command module builder.</param>
    /// <returns>The command module builder for chaining.</returns>
    public static CommandModuleBuilder UseSqliteUnitOfWork(this CommandModuleBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder
            .UseUnitOfWork<SqliteUnitOfWork>()
            .RegisterChildModule(new SqliteUnitOfWorkModule());
    }

    /// <summary>
    ///     Registers <see cref="SqliteUnitOfWork" /> as the command unit of work with a SQLite connection string.
    /// </summary>
    /// <param name="builder">The command module builder.</param>
    /// <param name="connectionString">The SQLite connection string.</param>
    /// <param name="pragmaOptions">Optional SQLite pragma and retry settings.</param>
    /// <returns>The command module builder for chaining.</returns>
    public static CommandModuleBuilder UseSqliteUnitOfWork(
        this CommandModuleBuilder builder,
        string connectionString,
        SqlitePragmaOptions? pragmaOptions = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        return builder.UseSqliteUnitOfWork(sqlite => sqlite.UseConnectionString(connectionString, pragmaOptions));
    }

    /// <summary>
    ///     Registers <see cref="SqliteUnitOfWork" /> as the command unit of work with an application-owned
    ///     <see cref="SqliteConnectionFactory" />.
    /// </summary>
    /// <param name="builder">The command module builder.</param>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <returns>The command module builder for chaining.</returns>
    public static CommandModuleBuilder UseSqliteUnitOfWork(
        this CommandModuleBuilder builder,
        SqliteConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(connectionFactory);

        return builder.UseSqliteUnitOfWork(sqlite => sqlite.UseConnectionFactory(connectionFactory));
    }

    /// <summary>
    ///     Registers <see cref="SqliteUnitOfWork" /> as the command unit of work and exposes <see cref="IUnitOfWork" />,
    ///     <see cref="IUnitOfWorkBoundary" />, and <see cref="ISqliteTransactionProvider" /> in the mediation scope.
    /// </summary>
    /// <param name="builder">The command module builder.</param>
    /// <param name="configure">The SQLite unit-of-work configuration action.</param>
    /// <returns>The command module builder for chaining.</returns>
    public static CommandModuleBuilder UseSqliteUnitOfWork(
        this CommandModuleBuilder builder,
        Action<SqliteUnitOfWorkModuleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        return builder
            .UseUnitOfWork<SqliteUnitOfWork>()
            .RegisterChildModule(new SqliteUnitOfWorkModule(configure));
    }

    /// <summary>
    ///     Registers the SQLite idempotency store as a command child module using a SQLite connection string.
    /// </summary>
    /// <param name="builder">The command module builder.</param>
    /// <param name="connectionString">The SQLite connection string.</param>
    /// <param name="pragmaOptions">Optional SQLite pragma and retry settings.</param>
    /// <returns>The command module builder for chaining.</returns>
    public static CommandModuleBuilder UseSqliteIdempotencyStore(
        this CommandModuleBuilder builder,
        string connectionString,
        SqlitePragmaOptions? pragmaOptions = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        return builder.UseSqliteIdempotencyStore(sqlite => sqlite.UseConnectionString(connectionString, pragmaOptions));
    }

    /// <summary>
    ///     Registers the SQLite idempotency store as a command child module.
    /// </summary>
    /// <param name="builder">The command module builder.</param>
    /// <param name="configure">The SQLite idempotency store configuration action.</param>
    /// <returns>The command module builder for chaining.</returns>
    public static CommandModuleBuilder UseSqliteIdempotencyStore(
        this CommandModuleBuilder builder,
        Action<SqliteIdempotencyModuleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        return builder.RegisterChildModule(new SqliteIdempotencyModule(configure));
    }
}
