using System;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Registers the SQLite recurring command single-flight lease and occurrence stores through
///     <see cref="CommandModuleBuilder" />.
/// </summary>
/// <example>
///     Register the lease and occurrence stores for an orders database:
///     <code>
///         builder.UseSqliteRecurringLease("Data Source=orders.db");
///     </code>
/// </example>
public static class CommandModuleBuilderSqliteExtensions
{
    /// <summary>
    ///     Registers the SQLite recurring command lease and occurrence store using a
    ///     <see cref="SqliteConnectionFactory" /> already registered in dependency injection.
    /// </summary>
    /// <param name="builder">The command builder that receives the recurring lease child module.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    public static CommandModuleBuilder UseSqliteRecurringLease(this CommandModuleBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.RegisterChildModule(new SqliteRecurringLeaseModule());
    }

    /// <summary>
    ///     Registers the SQLite recurring command lease and occurrence store with a SQLite connection string.
    /// </summary>
    /// <param name="builder">The command builder that receives the recurring lease child module.</param>
    /// <param name="connectionString">The SQLite connection string for the lease and occurrence tables.</param>
    /// <param name="pragmaOptions">Optional SQLite pragma and retry settings.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException"><paramref name="connectionString" /> is null, empty, or whitespace.</exception>
    public static CommandModuleBuilder UseSqliteRecurringLease(
        this CommandModuleBuilder builder,
        string connectionString,
        SqlitePragmaOptions? pragmaOptions = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        return builder.UseSqliteRecurringLease(sqlite => sqlite.UseConnectionString(connectionString, pragmaOptions));
    }

    /// <summary>
    ///     Registers the SQLite recurring command lease and occurrence store with an application-owned
    ///     <see cref="SqliteConnectionFactory" />.
    /// </summary>
    /// <param name="builder">The command builder that receives the recurring lease child module.</param>
    /// <param name="connectionFactory">The application-owned SQLite connection factory for the lease and occurrence tables.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="connectionFactory" /> is <see langword="null" />.
    /// </exception>
    public static CommandModuleBuilder UseSqliteRecurringLease(
        this CommandModuleBuilder builder,
        SqliteConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(connectionFactory);

        return builder.UseSqliteRecurringLease(sqlite => sqlite.UseConnectionFactory(connectionFactory));
    }

    /// <summary>
    ///     Registers the renewable SQLite lease row and occurrence store used by recurring commands.
    /// </summary>
    /// <param name="builder">The command builder that receives the recurring lease child module.</param>
    /// <param name="configure">The action that configures the SQLite recurring lease module builder.</param>
    /// <returns>The current builder, so registrations can be chained.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="configure" /> is <see langword="null" />.
    /// </exception>
    public static CommandModuleBuilder UseSqliteRecurringLease(
        this CommandModuleBuilder builder,
        Action<SqliteRecurringLeaseModuleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        return builder.RegisterChildModule(new SqliteRecurringLeaseModule(configure));
    }
}
