using System;
using LiteBus.Inbox.Abstractions;
using LiteBus.Messaging;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Inbox;

/// <summary>
///     Registers the inbox module in a LiteBus composition.
/// </summary>
public static class ModuleRegistryExtensions
{
    /// <summary>
    ///     Adds durable inbox processing to a LiteBus composition.
    /// </summary>
    /// <param name="builder">The LiteBus builder that receives the module registration.</param>
    /// <param name="builderAction">Configures the inbox module builder.</param>
    /// <returns>The current LiteBus builder.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="builderAction" /> is <see langword="null" />.
    /// </exception>
    /// <example>
    ///     Add inbox processing for order events:
    ///     <code>
    ///         builder.AddInbox(inbox => inbox.Contracts.Register&lt;OrderPlaced&gt;("orders.placed", 1));
    ///     </code>
    /// </example>
    public static ILiteBusBuilder AddInbox(
        this ILiteBusBuilder builder,
        Action<InboxModuleBuilder> builderAction)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(builderAction);

        builder.Modules.AddInboxModule(builderAction);
        return builder;
    }

    /// <summary>
    ///     Registers the inbox module, or configures the registered one again.
    /// </summary>
    /// <param name="moduleRegistry">The registry that receives the inbox module.</param>
    /// <param name="builderAction">Configures the inbox module builder.</param>
    /// <returns>The current module registry.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="moduleRegistry" /> or <paramref name="builderAction" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>
    ///     <see cref="InboxModule" /> declares its messaging dependency in the module graph, so registration order does
    ///     not affect validation. Calling this twice configures one module instead of registering a second one, so
    ///     several application modules can add to one composition.
    /// </remarks>
    public static IModuleRegistry AddInboxModule(this IModuleRegistry moduleRegistry, Action<InboxModuleBuilder> builderAction)
    {
        ArgumentNullException.ThrowIfNull(moduleRegistry);
        ArgumentNullException.ThrowIfNull(builderAction);

        var existing = moduleRegistry.Find<InboxModule>();

        if (existing is not null)
        {
            existing.Configure(builderAction, child => moduleRegistry.Register(child));
            return moduleRegistry;
        }

        moduleRegistry.Register(new InboxModule(builderAction));
        return moduleRegistry;
    }

    /// <summary>
    ///     Registers the inbox module with default settings.
    /// </summary>
    /// <param name="moduleRegistry">The registry that receives the inbox module.</param>
    /// <returns>The current module registry.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="moduleRegistry" /> is <see langword="null" />.</exception>
    /// <remarks>The complete graph validates the required messaging module.</remarks>
    public static IModuleRegistry AddInboxModule(this IModuleRegistry moduleRegistry)
    {
        return moduleRegistry.AddInboxModule(_ =>
        {
        });
    }
}
