using System;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Projections;

/// <summary>
///     Adds the projection module to a LiteBus composition through
///     <see cref="IModuleRegistry" /> and <see cref="ILiteBusBuilder" />.
/// </summary>
public static class ModuleRegistryExtensions
{
    /// <summary>
    ///     Adds read-model projections to a LiteBus composition.
    /// </summary>
    /// <param name="builder">The package-neutral LiteBus builder.</param>
    /// <param name="builderAction">The projection registration callback.</param>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> or <paramref name="builderAction" /> is <see langword="null" />.</exception>
    /// <example>
    ///     <code>
    ///         services.AddLiteBus(builder =&gt;
    ///         {
    ///             builder.AddProjections(projections =&gt;
    ///             {
    ///                 projections.UseInMemoryStorage();
    ///                 projections.RegisterStateless&lt;OrderPaidProjection, OrderSummary, Guid, OrderPaid&gt;("order-paid");
    ///             });
    ///         });
    ///     </code>
    /// </example>
    public static ILiteBusBuilder AddProjections(
        this ILiteBusBuilder builder,
        Action<ProjectionModuleBuilder> builderAction)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(builderAction);

        builder.Modules.AddProjectionModule(builderAction);
        return builder;
    }

    /// <summary>
    ///     Registers a projection module with a configuration callback, or configures the registered one again.
    /// </summary>
    /// <param name="moduleRegistry">The module registry to register the projection module with.</param>
    /// <param name="builderAction">Callback that configures the projection module builder.</param>
    /// <returns>The same <see cref="IModuleRegistry" />, for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="moduleRegistry" /> or <paramref name="builderAction" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>
    ///     <see cref="ProjectionModule" /> declares <see cref="IRequires{TModule}" /> for <see cref="Messaging.MessageModule" />.
    ///     The complete module graph validates that dependency independent of registration order. Calling this twice
    ///     configures one module instead of registering a second one, so several application modules can add to one
    ///     composition.
    /// </remarks>
    /// <example>
    ///     <code>
    /// services.AddLiteBus(builder =>
    /// {
    ///     builder.AddProjections(projections =>
    ///     {
    ///         projections.UseInMemoryStorage();
    ///         projections.RegisterFromAssembly(typeof(MyProjection).Assembly);
    ///     });
    ///     builder.AddEvents(evt => evt.RegisterFromAssembly(typeof(MyEvent).Assembly));
    /// });
    /// </code>
    /// </example>
    public static IModuleRegistry AddProjectionModule(this IModuleRegistry moduleRegistry, Action<ProjectionModuleBuilder> builderAction)
    {
        ArgumentNullException.ThrowIfNull(moduleRegistry);
        ArgumentNullException.ThrowIfNull(builderAction);

        var existing = moduleRegistry.Find<ProjectionModule>();

        if (existing is not null)
        {
            existing.Configure(builderAction, child => moduleRegistry.Register(child));
            return moduleRegistry;
        }

        moduleRegistry.Register(new ProjectionModule(builderAction));
        return moduleRegistry;
    }

    /// <summary>
    ///     Registers a projection module with default configuration.
    /// </summary>
    /// <param name="moduleRegistry">The module registry to register the projection module with.</param>
    /// <returns>The same <see cref="IModuleRegistry" />, for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="moduleRegistry" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>
    ///     Projection storage still has to be selected inside the configuration callback on the
    ///     parameterized overload. This overload registers the module with no configuration.
    /// </remarks>
    public static IModuleRegistry AddProjectionModule(this IModuleRegistry moduleRegistry)
    {
        return moduleRegistry.AddProjectionModule(_ =>
        {
        });
    }
}
