using System;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Projections.Storage.EntityFrameworkCore;

/// <summary>
///     Provides Entity Framework Core projection storage extensions for <see cref="ProjectionModuleBuilder" />.
/// </summary>
public static class ProjectionModuleBuilderEfCoreExtensions
{
    /// <summary>
    ///     Selects Entity Framework Core projection storage for the current projection composition.
    /// </summary>
    /// <typeparam name="TContext">The application database context type implementing <see cref="IProjectionDbContext" />.</typeparam>
    /// <param name="builder">The projection module builder.</param>
    /// <param name="configure">An optional callback to configure projection store options.</param>
    /// <returns>The current builder.</returns>
    public static ProjectionModuleBuilder UseEntityFrameworkCoreStorage<TContext>(
        this ProjectionModuleBuilder builder,
        Action<EntityFrameworkCoreProjectionStoreOptions>? configure = null)
        where TContext : DbContext, IProjectionDbContext
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new EntityFrameworkCoreProjectionStoreOptions();
        configure?.Invoke(options);
        options.Validate();

        return builder.RegisterStorage(new EfCoreProjectionModule<TContext>(options));
    }
}
