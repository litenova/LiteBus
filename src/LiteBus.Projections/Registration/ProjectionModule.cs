using System;
using System.Collections.Generic;
using System.Linq;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Registry;
using LiteBus.Projections.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Projections;

/// <summary>
///     Registers projection execution services and wires one event handler per projection into the shared message registry.
/// </summary>
/// <remarks>
///     <para>
///         For every registered projection the module registers the closed
///         <c>StatelessProjectionHandler</c> or <c>StatefulProjectionHandler</c> type into the shared
///         <see cref="IMessageRegistry" /> with the projection's <see cref="ProjectionDescriptor.SubscriberName" />,
///         so the event mediator fans a published event out to each projection and the outbox dispatches and retries
///         each projection with per-handler delivery under the projection's name rather than the adapter's full type
///         name. The adapter types carry no per-projection attributes themselves; the handler descriptor carries the
///         projection's <c>SubscriberName</c>, and the immediate dispatch flag travels on its
///         <see cref="ProjectionDescriptor" />.
///     </para>
///     <para>
///         Handler types are registered in dependency injection by plain type, the same shape
///         <c>ModuleRegistration.RegisterNewHandlers</c> uses, so a snapshot taken by a module that builds later
///         repeats an identical descriptor instead of conflicting with it. The handlers resolve everything they
///         need from the container: the projection, the transaction runner, the ambient execution context, and the
///         projection registry that names them.
///     </para>
/// </remarks>
public sealed class ProjectionModule : ICompositeModule, IRequires<MessageModule>
{
    /// <summary>
    ///     The configuration callbacks invoked while the module graph declares children, in registration order.
    /// </summary>
    private readonly List<Action<ProjectionModuleBuilder>> _configurations = [];

    /// <summary>
    ///     The child modules already declared through the module registry, compared by reference.
    /// </summary>
    private readonly List<IModule> _declaredChildren = [];

    /// <summary>
    ///     The builder populated while the module graph declares children.
    /// </summary>
    private ProjectionModuleBuilder? _builder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ProjectionModule" /> class.
    /// </summary>
    /// <param name="configure">The projection configuration callback.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="configure" /> is <see langword="null" />.</exception>
    public ProjectionModule(Action<ProjectionModuleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);

        _configurations.Add(configure);
    }

    /// <inheritdoc />
    public CompositeModuleBuildOrder BuildOrder => CompositeModuleBuildOrder.ChildrenFirst;

    /// <inheritdoc />
    public void DeclareChildren(Action<IModule> registerChild)
    {
        ArgumentNullException.ThrowIfNull(registerChild);

        _builder = new ProjectionModuleBuilder();

        foreach (var configure in _configurations)
        {
            configure(_builder);
        }

        DeclareChild(_builder.CollectStorageModule(), registerChild);
    }

    /// <summary>
    ///     Runs an additional configuration callback on this module's builder and declares new child modules.
    /// </summary>
    /// <param name="builderAction">The additional projection configuration callback.</param>
    /// <param name="registerChild">Registers each newly declared child module with the module registry.</param>
    /// <exception cref="ArgumentNullException">
    ///     Thrown when <paramref name="builderAction" /> or <paramref name="registerChild" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>
    ///     Called by the registration extensions when <c>AddProjections</c> configures an already registered
    ///     module again, so several application modules add to one composition. Storage stays single: selecting a
    ///     second storage implementation throws, exactly as a second <c>RegisterStorage</c> call does.
    /// </remarks>
    internal void Configure(Action<ProjectionModuleBuilder> builderAction, Action<IModule> registerChild)
    {
        ArgumentNullException.ThrowIfNull(builderAction);
        ArgumentNullException.ThrowIfNull(registerChild);

        var moduleBuilder = _builder ?? throw new DurableStorageConfigurationException(
            "ProjectionModule.Configure was called without a prior DeclareChildren call. Register the module through IModuleRegistry.");

        builderAction(moduleBuilder);

        DeclareChild(moduleBuilder.CollectStorageModule(), registerChild);
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        if (_builder is null)
        {
            throw new LiteBusConfigurationException(
                "ProjectionModule.Build was called without a prior DeclareChildren call. Register the module through IModuleRegistry.");
        }

        var registry = _builder.CollectRegistry();
        var options = _builder.CollectOptions();

        ValidateNoDuplicateProjectionTypes(registry);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IProjectionRegistry),
            registry));

        configuration.DependencyRegistry.RegisterCollection(DependencyDescriptor.ForCollection(
            typeof(ICompositionSectionSource),
            registry));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ProjectionOptions),
            options));

        var messageRegistry = configuration.GetOrCreateContext(MessageRegistryFactory.Create);

        foreach (var descriptor in registry.List())
        {
            var serviceType = ResolveServiceType(descriptor);

            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                serviceType,
                descriptor.ProjectionType));

            var handlerType = ResolveHandlerType(descriptor);

            messageRegistry.Register(handlerType, descriptor.SubscriberName);
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                handlerType,
                handlerType,
                InstanceLifetime.Scoped));
        }
    }

    /// <summary>
    ///     Resolves the closed projection interface contract for a descriptor.
    /// </summary>
    /// <param name="descriptor">The projection descriptor.</param>
    /// <returns>The closed projection service contract type.</returns>
    private static Type ResolveServiceType(ProjectionDescriptor descriptor)
    {
        if (descriptor.ContextType is not null)
        {
            return (descriptor.IsStateful
                ? typeof(IEnrichedStatefulProjection<,,,>)
                : typeof(IEnrichedProjection<,,,>))
                .MakeGenericType(descriptor.ReadModelType, descriptor.KeyType, descriptor.EventType, descriptor.ContextType);
        }

        return (descriptor.IsStateful
            ? typeof(IStatefulProjection<,,>)
            : typeof(IProjection<,,>))
            .MakeGenericType(descriptor.ReadModelType, descriptor.KeyType, descriptor.EventType);
    }

    /// <summary>
    ///     Resolves the closed event handler adapter type for a descriptor.
    /// </summary>
    /// <param name="descriptor">The projection descriptor.</param>
    /// <returns>The closed event handler type registered into the message registry.</returns>
    private static Type ResolveHandlerType(ProjectionDescriptor descriptor)
    {
        if (descriptor.ContextType is not null)
        {
            return (descriptor.IsStateful
                ? typeof(EnrichedStatefulProjectionHandler<,,,>)
                : typeof(EnrichedStatelessProjectionHandler<,,,>))
                .MakeGenericType(descriptor.ReadModelType, descriptor.KeyType, descriptor.EventType, descriptor.ContextType);
        }

        return (descriptor.IsStateful
            ? typeof(StatefulProjectionHandler<,,>)
            : typeof(StatelessProjectionHandler<,,>))
            .MakeGenericType(descriptor.ReadModelType, descriptor.KeyType, descriptor.EventType);
    }

    /// <summary>
    ///     Rejects one projection implementation type registered under more than one projection name.
    /// </summary>
    /// <param name="registry">The registry holding every descriptor collected from configuration callbacks.</param>
    /// <exception cref="LiteBusConfigurationException">
    ///     The same projection type appears under multiple names, so its handlers would register twice.
    /// </exception>
    private static void ValidateNoDuplicateProjectionTypes(ProjectionRegistry registry)
    {
        foreach (var group in registry.List().GroupBy(descriptor => descriptor.ProjectionType))
        {
            var names = group.Select(descriptor => descriptor.ProjectionName).ToArray();

            if (names.Length > 1)
            {
                throw new LiteBusConfigurationException(
                    $"Projection type '{group.Key.FullName}' is registered under multiple projection names " +
                    $"({string.Join(", ", names)}). Register each projection type once under one stable name; " +
                    "a handler per name would register the same implementation more than once.");
            }
        }
    }

    /// <summary>
    ///     Declares one child module unless the same instance was already declared.
    /// </summary>
    /// <param name="subModule">The child module collected from the builder.</param>
    /// <param name="registerChild">Registers the child module with the module registry.</param>
    private void DeclareChild(IModule subModule, Action<IModule> registerChild)
    {
        foreach (var declared in _declaredChildren)
        {
            if (ReferenceEquals(declared, subModule))
            {
                return;
            }
        }

        registerChild(subModule);
        _declaredChildren.Add(subModule);
    }
}
