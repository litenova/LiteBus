using System;
using LiteBus.Messaging;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Commands;

/// <summary>
///     Adds the command axis to a LiteBus composition and registers its module.
/// </summary>
public static class ModuleRegistryExtensions
{
    /// <summary>
    ///     Adds command mediation to a LiteBus composition.
    /// </summary>
    /// <param name="builder">The package-neutral LiteBus builder.</param>
    /// <param name="builderAction">Configures the command module builder.</param>
    /// <returns>The builder, for chaining further registrations.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="builderAction" /> is <see langword="null" />.
    /// </exception>
    public static ILiteBusBuilder AddCommands(
        this ILiteBusBuilder builder,
        Action<CommandModuleBuilder> builderAction)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(builderAction);

        builder.Modules.AddCommandModule(builderAction);
        return builder;
    }

    /// <summary>
    ///     Registers the command module, or reconfigures the registered module when one exists.
    /// </summary>
    /// <param name="moduleRegistry">The registry that receives the command module.</param>
    /// <param name="builderAction">Configures the command module builder.</param>
    /// <returns>The module registry, for chaining further registrations.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="moduleRegistry" /> or <paramref name="builderAction" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>
    ///     <see cref="CommandModule" /> declares <see cref="IRequires{TModule}" /> for <see cref="MessageModule" />.
    ///     The complete module graph validates that dependency independent of registration order. Calling this twice
    ///     configures one module instead of registering a second one, so several application modules can add to one
    ///     composition.
    /// </remarks>
    /// <example>
    ///     <code>
    /// services.AddLiteBus(builder =>
    /// {
    ///     builder.AddCommands(cmd =>
    ///     {
    ///         cmd.RegisterFromAssembly(typeof(PlaceOrderCommand).Assembly);
    ///     });
    ///     builder.AddMessaging(msg => { /* optional core config */ });
    /// });
    /// </code>
    /// </example>
    public static IModuleRegistry AddCommandModule(this IModuleRegistry moduleRegistry, Action<CommandModuleBuilder> builderAction)
    {
        ArgumentNullException.ThrowIfNull(moduleRegistry);
        ArgumentNullException.ThrowIfNull(builderAction);

        var existing = moduleRegistry.Find<CommandModule>();

        if (existing is not null)
        {
            existing.Configure(builderAction, child => moduleRegistry.Register(child));
            return moduleRegistry;
        }

        moduleRegistry.Register(new CommandModule(builderAction));
        return moduleRegistry;
    }
}
