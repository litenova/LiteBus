using System;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Commands.Storage.EntityFrameworkCore;

/// <summary>
///     Registers Entity Framework Core unit-of-work and idempotency storage through <see cref="CommandModuleBuilder" />.
/// </summary>
public static class CommandModuleBuilderEfCoreExtensions
{
    /// <summary>
    ///     Commits the scoped Entity Framework Core <typeparamref name="TContext" /> when a command mediation succeeds
    ///     and rolls back the opened transaction when it does not.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <param name="builder">The command module builder.</param>
    /// <returns>The command module builder for chaining.</returns>
    public static CommandModuleBuilder UseEntityFrameworkCoreUnitOfWork<TContext>(this CommandModuleBuilder builder)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UseUnitOfWork<EfCoreUnitOfWork<TContext>>();
    }

    /// <summary>
    ///     Registers the Entity Framework Core idempotency store as a command child module.
    /// </summary>
    /// <typeparam name="TContext">The application database context type implementing <see cref="IIdempotencyDbContext" />.</typeparam>
    /// <param name="builder">The command module builder.</param>
    /// <param name="configure">An optional callback to configure idempotency store options.</param>
    /// <returns>The command module builder for chaining.</returns>
    public static CommandModuleBuilder UseEntityFrameworkCoreIdempotencyStore<TContext>(
        this CommandModuleBuilder builder,
        Action<EntityFrameworkCoreIdempotencyStoreOptions>? configure = null)
        where TContext : DbContext, IIdempotencyDbContext
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new EntityFrameworkCoreIdempotencyStoreOptions();
        configure?.Invoke(options);
        options.Validate();

        return builder.RegisterChildModule(new EfCoreIdempotencyModule<TContext>(options));
    }
}
