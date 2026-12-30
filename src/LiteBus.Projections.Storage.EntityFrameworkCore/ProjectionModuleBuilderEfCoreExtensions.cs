using System;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Projections.Storage.EntityFrameworkCore;

/// <summary>
///     Selects Entity Framework Core read-model storage on a <see cref="ProjectionModuleBuilder" />.
/// </summary>
public static class ProjectionModuleBuilderEfCoreExtensions
{
    /// <summary>
    ///     Selects Entity Framework Core projection storage for the current projection composition.
    /// </summary>
    /// <typeparam name="TContext">The application database context type implementing <see cref="IProjectionDbContext" />.</typeparam>
    /// <param name="builder">The projection module builder.</param>
    /// <param name="configure">Optional callback that configures the projection store options.</param>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException"><c>TableName</c> in the configured options is blank.</exception>
    /// <example>
    ///     <code>
    ///         builder.AddProjections(projections =&gt;
    ///         {
    ///             projections.UseEntityFrameworkCoreStorage&lt;AppDbContext&gt;();
    ///             projections.RegisterFromAssembly(typeof(OrderPaidProjection).Assembly);
    ///         });
    ///     </code>
    /// </example>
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
