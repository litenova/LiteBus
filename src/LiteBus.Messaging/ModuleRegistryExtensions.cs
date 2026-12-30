using System;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Messaging;

/// <summary>
///     Registers the messaging module on a LiteBus builder or module registry.
/// </summary>
public static class ModuleRegistryExtensions
{
    /// <summary>
    ///     Adds the messaging core and configures message contracts, serialization, and handlers.
    /// </summary>
    /// <param name="builder">Package-neutral LiteBus builder receiving the messaging module.</param>
    /// <param name="builderAction">Messaging configuration callback applied when the message module builds.</param>
    /// <returns>The current LiteBus builder.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="builderAction" /> is <see langword="null" />.
    /// </exception>
    /// <example>
    ///     <code><![CDATA[
    /// builder.AddMessaging(messaging => messaging.RegisterFromAssembly(typeof(PlaceOrderHandler).Assembly));
    /// ]]></code>
    /// </example>
    public static ILiteBusBuilder AddMessaging(
        this ILiteBusBuilder builder,
        Action<MessageModuleBuilder> builderAction)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(builderAction);

        builder.Modules.AddMessageModule(builderAction);
        return builder;
    }

    /// <summary>
    ///     Registers a message module with the specified configuration, or configures the registered one again.
    /// </summary>
    /// <param name="moduleRegistry">Module registry to register the message module with.</param>
    /// <param name="builderAction">Action configuring the message module builder.</param>
    /// <returns>The current <see cref="IModuleRegistry" /> for method chaining.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="moduleRegistry" /> or <paramref name="builderAction" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>
    ///     Dependent modules declare their dependency on the message module through <see cref="IRequires{TModule}" />,
    ///     so callback order does not affect graph validation. A repeated call configures the one registered module
    ///     instead of registering a second one.
    /// </remarks>
    /// <example>
    ///     <code>
    /// services.AddLiteBus(builder =>
    /// {
    ///     builder.AddMessaging(msg =>
    ///     {
    ///         msg.RegisterFromAssembly(typeof(MyHandler).Assembly);
    ///     });
    ///     builder.AddCommands(cmd => { /* ... */ });
    ///     builder.AddEvents(evt => { /* ... */ });
    /// });
    /// </code>
    /// </example>
    public static IModuleRegistry AddMessageModule(this IModuleRegistry moduleRegistry, Action<MessageModuleBuilder> builderAction)
    {
        ArgumentNullException.ThrowIfNull(moduleRegistry);
        ArgumentNullException.ThrowIfNull(builderAction);

        var existing = moduleRegistry.Find<MessageModule>();

        if (existing is not null)
        {
            existing.Configure(builderAction, child => moduleRegistry.Register(child));
            return moduleRegistry;
        }

        moduleRegistry.Register(new MessageModule(builderAction));
        return moduleRegistry;
    }
}
