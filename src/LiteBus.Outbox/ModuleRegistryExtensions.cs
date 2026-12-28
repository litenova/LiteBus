using System;
using LiteBus.Messaging;
using LiteBus.Outbox.Abstractions;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Outbox;

/// <summary>
///     Registers the outbox module on a LiteBus composition and on a module registry.
/// </summary>
public static class ModuleRegistryExtensions
{
    /// <summary>
    ///     Adds durable outbox processing to a LiteBus composition.
    /// </summary>
    /// <param name="builder">Package-neutral LiteBus builder.</param>
    /// <param name="builderAction">Outbox configuration callback applied to the outbox builder.</param>
    /// <returns>The current LiteBus builder.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="builderAction" /> is <see langword="null" />.
    /// </exception>
    public static ILiteBusBuilder AddOutbox(
        this ILiteBusBuilder builder,
        Action<OutboxModuleBuilder> builderAction)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(builderAction);

        builder.Modules.AddOutboxModule(builderAction);
        return builder;
    }

    /// <summary>
    ///     Registers the outbox module, or configures the registered one again.
    /// </summary>
    /// <param name="moduleRegistry">Module registry.</param>
    /// <param name="builderAction">Outbox module configuration action applied to the outbox builder.</param>
    /// <returns>The current module registry.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="moduleRegistry" /> or <paramref name="builderAction" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>
    ///     <see cref="OutboxModule" /> declares its messaging dependency in the module graph, so registration order does
    ///     not affect validation. Calling this twice configures one module instead of registering a second one, so
    ///     several application modules can add to one composition.
    /// </remarks>
    public static IModuleRegistry AddOutboxModule(this IModuleRegistry moduleRegistry, Action<OutboxModuleBuilder> builderAction)
    {
        ArgumentNullException.ThrowIfNull(moduleRegistry);
        ArgumentNullException.ThrowIfNull(builderAction);

        var existing = moduleRegistry.Find<OutboxModule>();

        if (existing is not null)
        {
            existing.Configure(builderAction, child => moduleRegistry.Register(child));
            return moduleRegistry;
        }

        moduleRegistry.Register(new OutboxModule(builderAction));
        return moduleRegistry;
    }

    /// <summary>
    ///     Registers the outbox module with default settings.
    /// </summary>
    /// <param name="moduleRegistry">Module registry.</param>
    /// <returns>The current module registry.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="moduleRegistry" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>The complete graph validates the required messaging module.</remarks>
    public static IModuleRegistry AddOutboxModule(this IModuleRegistry moduleRegistry)
    {
        return moduleRegistry.AddOutboxModule(_ =>
        {
        });
    }
}
