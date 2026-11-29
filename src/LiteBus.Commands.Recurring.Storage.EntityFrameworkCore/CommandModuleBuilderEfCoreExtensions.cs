using System;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;

/// <summary>
///     Provides Entity Framework Core single-flight lease extensions for <see cref="CommandModuleBuilder" />.
/// </summary>
public static class CommandModuleBuilderEfCoreExtensions
{
    /// <summary>
    ///     Registers the Entity Framework Core recurring command lease and occurrence store as a command child module.
    /// </summary>
    /// <typeparam name="TContext">The application database context type implementing <see cref="IRecurringDbContext" />.</typeparam>
    /// <param name="builder">The command module builder.</param>
    /// <param name="configure">An optional callback to configure recurring lease and occurrence options.</param>
    /// <returns>The command module builder for chaining.</returns>
    public static CommandModuleBuilder UseEntityFrameworkCoreRecurringLease<TContext>(
        this CommandModuleBuilder builder,
        Action<EntityFrameworkCoreRecurringLeaseOptions>? configure = null)
        where TContext : DbContext, IRecurringDbContext
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new EntityFrameworkCoreRecurringLeaseOptions();
        configure?.Invoke(options);
        options.Validate();

        return builder.RegisterChildModule(new EfCoreRecurringLeaseModule<TContext>(options));
    }
}
