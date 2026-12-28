using System;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Commands.Nesting;

/// <summary>
///     Registers the rule that forbids dispatching more than one independent command commit boundary within an
///     enclosing non-command mediation scope.
/// </summary>
/// <remarks>
///     Declared as a child of <see cref="CommandModule" /> through
///     <see cref="CommandModuleBuilderNestingExtensions.ForbidMultipleCommandsPerScope(CommandModuleBuilder)" />,
///     so the rule is composed inside <c>AddCommands</c> and cannot be registered without the axis it guards.
/// </remarks>
internal sealed class ForbidMultipleCommandsPerScopeModule : IModule
{
    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        configuration.DependencyRegistry.RegisterCollection(DependencyDescriptor.ForCollection(
            typeof(IMediationNestingRule),
            typeof(ForbidMultipleCommandsPerScopeRule),
            InstanceLifetime.Singleton));
    }
}
