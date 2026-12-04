using System;
using LiteBus.Commands;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.EntityFrameworkCore.Sqlite;

/// <summary>
///     Registers the Entity Framework Core SQLite unit of work through <see cref="CommandModuleBuilder" />.
/// </summary>
public static class CommandModuleBuilderEfCoreSqliteExtensions
{
    /// <summary>
    ///     Registers <see cref="EfCoreSqliteUnitOfWork{TContext}" /> as the command unit of work using a
    ///     <see cref="SqliteConnectionFactory" /> already registered in dependency injection.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <param name="builder">The command module builder.</param>
    /// <returns>The command module builder for chaining.</returns>
    public static CommandModuleBuilder UseEfCoreSqliteUnitOfWork<TContext>(this CommandModuleBuilder builder)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder
            .UseUnitOfWork<EfCoreSqliteUnitOfWork<TContext>>()
            .RegisterChildModule(new EfCoreSqliteUnitOfWorkModule<TContext>());
    }

    /// <summary>
    ///     Registers <see cref="EfCoreSqliteUnitOfWork{TContext}" /> as the command unit of work with a SQLite
    ///     connection string.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <param name="builder">The command module builder.</param>
    /// <param name="connectionString">The SQLite connection string.</param>
    /// <param name="pragmaOptions">Optional SQLite pragma and retry settings.</param>
    /// <returns>The command module builder for chaining.</returns>
    public static CommandModuleBuilder UseEfCoreSqliteUnitOfWork<TContext>(
        this CommandModuleBuilder builder,
        string connectionString,
        SqlitePragmaOptions? pragmaOptions = null)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        return builder.UseEfCoreSqliteUnitOfWork<TContext>(sqlite => sqlite.UseConnectionString(connectionString, pragmaOptions));
    }

    /// <summary>
    ///     Registers <see cref="EfCoreSqliteUnitOfWork{TContext}" /> as the command unit of work with an
    ///     application-owned <see cref="SqliteConnectionFactory" />.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <param name="builder">The command module builder.</param>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <returns>The command module builder for chaining.</returns>
    public static CommandModuleBuilder UseEfCoreSqliteUnitOfWork<TContext>(
        this CommandModuleBuilder builder,
        SqliteConnectionFactory connectionFactory)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(connectionFactory);

        return builder.UseEfCoreSqliteUnitOfWork<TContext>(sqlite => sqlite.UseConnectionFactory(connectionFactory));
    }

    /// <summary>
    ///     Registers <see cref="EfCoreSqliteUnitOfWork{TContext}" /> as the command unit of work and exposes
    ///     <see cref="IUnitOfWork" />, <see cref="IUnitOfWorkBoundary" />, and
    ///     <see cref="ISqliteTransactionProvider" /> in the mediation scope.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <param name="builder">The command module builder.</param>
    /// <param name="configure">The SQLite unit-of-work configuration action.</param>
    /// <returns>The command module builder for chaining.</returns>
    public static CommandModuleBuilder UseEfCoreSqliteUnitOfWork<TContext>(
        this CommandModuleBuilder builder,
        Action<EfCoreSqliteUnitOfWorkModuleBuilder> configure)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        return builder
            .UseUnitOfWork<EfCoreSqliteUnitOfWork<TContext>>()
            .RegisterChildModule(new EfCoreSqliteUnitOfWorkModule<TContext>(configure));
    }
}
