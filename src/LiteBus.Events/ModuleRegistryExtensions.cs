using System;
using LiteBus.Messaging;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Events;

/// <summary>
///     Adds the event axis to a LiteBus composition and registers its module.
/// </summary>
public static class ModuleRegistryExtensions
{
    /// <summary>
    ///     Adds event mediation to a LiteBus composition.
    /// </summary>
    /// <param name="builder">The package-neutral LiteBus builder.</param>
    /// <param name="builderAction">Configures the event module builder.</param>
    /// <returns>The builder, for chaining further registrations.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="builderAction" /> is <see langword="null" />.
    /// </exception>
    public static ILiteBusBuilder AddEvents(
        this ILiteBusBuilder builder,
        Action<EventModuleBuilder> builderAction)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(builderAction);

        builder.Modules.AddEventModule(builderAction);
        return builder;
    }

    /// <summary>
    ///     Registers the event module, or reconfigures the registered module when one exists.
    /// </summary>
    /// <param name="moduleRegistry">The registry that receives the event module.</param>
    /// <param name="builderAction">Configures the event module builder.</param>
    /// <returns>The module registry, for chaining further registrations.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="moduleRegistry" /> or <paramref name="builderAction" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>
    ///     <see cref="EventModule" /> declares <see cref="IRequires{TModule}" /> for <see cref="MessageModule" />.
    ///     The complete module graph validates that dependency independent of registration order. Calling this twice
    ///     configures one module instead of registering a second one, so several application modules can add to one
    ///     composition.
    /// </remarks>
    /// <example>
    ///     <code>
    /// services.AddLiteBus(builder =>
    /// {
    ///     builder.AddEvents(evt =>
    ///     {
    ///         evt.RegisterFromAssembly(typeof(OrderPlacedEvent).Assembly);
    ///     });
    ///     builder.AddMessaging(msg => { /* optional core config */ });
    /// });
    /// </code>
    /// </example>
    public static IModuleRegistry AddEventModule(this IModuleRegistry moduleRegistry, Action<EventModuleBuilder> builderAction)
    {
        ArgumentNullException.ThrowIfNull(moduleRegistry);
        ArgumentNullException.ThrowIfNull(builderAction);

        var existing = moduleRegistry.Find<EventModule>();

        if (existing is not null)
        {
            existing.Configure(builderAction, child => moduleRegistry.Register(child));
            return moduleRegistry;
        }

        moduleRegistry.Register(new EventModule(builderAction));
        return moduleRegistry;
    }

    /// <summary>
    ///     Adds event mediation with no registrations.
    /// </summary>
    /// <param name="moduleRegistry">The registry that receives the event module.</param>
    /// <returns>The module registry, for chaining further registrations.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="moduleRegistry" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>
    ///     The complete module graph validates the event module's messaging dependency independent of registration order.
    /// </remarks>
    /// <example>
    ///     <code>
    /// services.AddLiteBus(builder =>
    /// {
    ///     builder.AddMessaging(_ => { });
    ///     builder.AddEvents(_ => { });
    /// });
    /// </code>
    /// </example>
    public static IModuleRegistry AddEventModule(this IModuleRegistry moduleRegistry)
    {
        return moduleRegistry.AddEventModule(_ =>
        {
        });
    }
}
