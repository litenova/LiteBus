using System;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;

/// <summary>
///     Registers the Entity Framework Core recurring command lease and occurrence store on a
///     <see cref="CommandModuleBuilder" />.
/// </summary>
/// <example>
///     Register the lease and occurrence store with a custom lease duration:
///     <code>
///         builder.UseEntityFrameworkCoreRecurringLease&lt;MyDbContext&gt;(options =>
///             options.LeaseDuration = TimeSpan.FromSeconds(30));
///     </code>
/// </example>
public static class CommandModuleBuilderEfCoreExtensions
{
    /// <summary>
    ///     Registers the Entity Framework Core recurring command lease and occurrence store as a command child module.
    /// </summary>
    /// <typeparam name="TContext">The application database context type implementing <see cref="IRecurringDbContext" />.</typeparam>
    /// <param name="builder">The command module builder that receives the child module.</param>
    /// <param name="configure">Optional action that configures lease table, occurrence table, and timing options.</param>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">A configured table name is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A configured lease or renewal duration is zero or negative, or the renewal interval is set at or above the lease duration.</exception>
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
