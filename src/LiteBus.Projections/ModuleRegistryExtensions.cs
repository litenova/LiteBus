using System;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Projections;

/// <summary>
///     Provides extension methods for <see cref="IModuleRegistry" /> to register projection-related modules.
/// </summary>
public static class ModuleRegistryExtensions
{
    /// <summary>
    ///     Adds read-model projections to a LiteBus composition.
    /// </summary>
    /// <param name="builder">The package-neutral LiteBus builder.</param>
    /// <param name="builderAction">The projection registration callback.</param>
    /// <returns>The current LiteBus builder.</returns>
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
    ///     Registers a projection module with the specified configuration, or configures the registered one again.
    /// </summary>
    /// <param name="moduleRegistry">The module registry to register the projection module with.</param>
    /// <param name="builderAction">An action to configure the projection module builder.</param>
    /// <returns>The current <see cref="IModuleRegistry" /> instance for method chaining.</returns>
    /// <exception cref="ArgumentNullException">
    ///     Thrown when <paramref name="moduleRegistry" /> or <paramref name="builderAction" /> is <see langword="null" />.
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
    /// <returns>The current <see cref="IModuleRegistry" /> instance for method chaining.</returns>
    /// <exception cref="ArgumentNullException">
    ///     Thrown when <paramref name="moduleRegistry" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>
    ///     The projection storage still has to be selected inside the configuration callback; the parameterless
    ///     overload only exists so the module shape matches the other axes.
    /// </remarks>
    public static IModuleRegistry AddProjectionModule(this IModuleRegistry moduleRegistry)
    {
        return moduleRegistry.AddProjectionModule(_ =>
        {
        });
    }
}
