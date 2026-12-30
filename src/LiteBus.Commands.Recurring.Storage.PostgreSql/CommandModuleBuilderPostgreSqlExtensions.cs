using System;
using LiteBus.Commands;

namespace LiteBus.Commands.Recurring.Storage.PostgreSql;

/// <summary>
///     Registers PostgreSQL single-flight leases on a <see cref="CommandModuleBuilder" />.
/// </summary>
public static class CommandModuleBuilderPostgreSqlExtensions
{
    /// <summary>
    ///     Registers the renewable PostgreSQL lease row used by recurring commands that require single-flight.
    /// </summary>
    /// <param name="builder">The commands module builder this lease module attaches to.</param>
    /// <param name="configure">Configures the data source, options, and schema initialization.</param>
    /// <returns>The same builder instance, so calls can chain.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="configure" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>
    ///     Each acquisition upserts one row in <c>litebus_recurring_leases</c> (configurable through
    ///     <see cref="PostgreSqlRecurringLeaseOptions" />) and renews it in the background while the pass holds it.
    ///     When a holder stops renewing, another instance can take the row once the lease lapses on the database
    ///     clock. Each statement opens its own pooled connection and no connection is held between statements, so
    ///     the lease works behind PgBouncer in transaction mode. Loops opt in per registration with
    ///     <see cref="RecurringCommandHostOptions.RequireLease" />. The module also registers the PostgreSQL
    ///     occurrence store behind <see cref="IRecurringOccurrenceStore" />, backed by
    ///     <c>litebus_recurring_occurrences</c> (configurable through
    ///     <see cref="PostgreSqlRecurringLeaseOptions" />).
    /// </remarks>
    /// <example>
    ///     Register a recurring command that requires a single-flight lease:
    ///     <code>
    ///         registry.AddCommands(commands => commands
    ///             .RegisterFromAssembly(typeof(SendDueRemindersCommand).Assembly)
    ///             .UsePostgreSqlRecurringLease(postgres =>
    ///             {
    ///                 postgres.UseConnectionString(configuration.GetConnectionString("OrdersDb")!);
    ///                 postgres.UseOptions(new PostgreSqlRecurringLeaseOptions
    ///                 {
    ///                     LeaseDuration = TimeSpan.FromSeconds(30)
    ///                 });
    ///             })
    ///             .AddRecurring(
    ///                 () => new SendDueRemindersCommand { BatchSize = 50 },
    ///                 host => host.RequireLease = true));
    ///     </code>
    /// </example>
    public static CommandModuleBuilder UsePostgreSqlRecurringLease(
        this CommandModuleBuilder builder,
        Action<PostgreSqlRecurringLeaseModuleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        return builder.RegisterChildModule(new PostgreSqlRecurringLeaseModule(configure));
    }
}
