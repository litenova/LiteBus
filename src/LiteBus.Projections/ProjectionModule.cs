using System;
using LiteBus.Projections.Abstractions;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Projections;

/// <summary>
///     Registers projection execution services used by the post-commit projection handlers.
/// </summary>
public sealed class ProjectionModule : ICompositeModule
{
    /// <summary>
    ///     The projection configuration callback supplied at registration time.
    /// </summary>
    private readonly Action<ProjectionModuleBuilder> configure;

    /// <summary>
    ///     The builder populated while the module graph declares children.
    /// </summary>
    private ProjectionModuleBuilder? builder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ProjectionModule" /> class.
    /// </summary>
    /// <param name="configure">The projection configuration callback.</param>
    public ProjectionModule(Action<ProjectionModuleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        this.configure = configure;
    }

    /// <inheritdoc />
    public CompositeModuleBuildOrder BuildOrder => CompositeModuleBuildOrder.ChildrenFirst;

    /// <inheritdoc />
    public void DeclareChildren(Action<IModule> registerChild)
    {
        ArgumentNullException.ThrowIfNull(registerChild);

        this.builder = new ProjectionModuleBuilder();
        this.configure(this.builder);
        registerChild(this.builder.CollectStorageModule());
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        if (this.builder is null)
        {
            throw new Runtime.Abstractions.Exceptions.LiteBusConfigurationException(
                "ProjectionModule.Build was called without a prior DeclareChildren call. Register the module through IModuleRegistry.");
        }

        var registry = this.builder.CollectRegistry();
        var options = this.builder.CollectOptions();

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IProjectionRegistry),
            registry));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ProjectionOptions),
            options));

        foreach (var descriptor in registry.List())
        {
            var serviceType = (descriptor.IsStateful
                ? typeof(IStatefulProjection<,,>)
                : typeof(IProjection<,,>)).MakeGenericType(descriptor.ReadModelType, descriptor.KeyType, descriptor.EventType);

            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                serviceType,
                descriptor.ProjectionType));
        }
    }
}
