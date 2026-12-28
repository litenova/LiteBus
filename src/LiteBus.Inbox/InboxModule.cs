using System;
using System.Collections.Generic;
using LiteBus.Inbox.Abstractions;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Inbox;

/// <summary>
///     Module for configuring inbox acceptance and processing orchestration.
/// </summary>
public sealed class InboxModule : ICompositeModule, IRequires<MessageModule>
{
    private readonly Action<InboxModuleBuilder> _configure;

    private InboxModuleBuilder? _builder;

    private readonly List<IModule> _declaredChildren = [];

    /// <summary>
    ///     Creates an inbox module from the supplied configuration action.
    /// </summary>
    /// <param name="configure">Configures the inbox module builder.</param>
    /// <exception cref="ArgumentNullException"><paramref name="configure" /> is <see langword="null" />.</exception>
    public InboxModule(Action<InboxModuleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _configure = configure;
    }

    /// <summary>
    ///     Runs an additional configuration callback on the existing inbox builder and declares new child modules.
    /// </summary>
    /// <param name="builderAction">The additional inbox configuration callback.</param>
    /// <param name="registerChild">Registers each newly declared child module with the module registry.</param>
    internal void Configure(Action<InboxModuleBuilder> builderAction, Action<IModule> registerChild)
    {
        ArgumentNullException.ThrowIfNull(builderAction);
        ArgumentNullException.ThrowIfNull(registerChild);

        var moduleBuilder = _builder ?? throw new DurableStorageConfigurationException(
            "InboxModule.Configure was called without a prior DeclareChildren call. " +
            "Register the module through IModuleRegistry.");

        builderAction(moduleBuilder);

        foreach (var subModule in moduleBuilder.CollectSubModules())
        {
            if (IsAlreadyDeclared(subModule))
            {
                continue;
            }

            registerChild(subModule);
            _declaredChildren.Add(subModule);
        }
    }

    /// <inheritdoc />
    public void DeclareChildren(Action<IModule> registerChild)
    {
        ArgumentNullException.ThrowIfNull(registerChild);

        _builder = new InboxModuleBuilder();
        _configure(_builder);

        foreach (var subModule in _builder.CollectSubModules())
        {
            registerChild(subModule);
            _declaredChildren.Add(subModule);
        }
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        if (_builder is null)
        {
            throw new DurableStorageConfigurationException(
                "InboxModule.Build was called without a prior DeclareChildren call. " +
                "Register the module through IModuleRegistry.");
        }

        if (!_builder.IsStorageConfigured)
        {
            throw new DurableStorageConfigurationException(
                "Inbox storage is required because AddInboxModule registers IInbox and related writer services. " +
                "Call UseInMemoryStorage, UsePostgreSqlStorage, or UseEntityFrameworkCoreStorage inside AddInboxModule(...).");
        }

        if (_builder.IsInboxProcessorEnabled && !_builder.IsDispatcherConfigured)
        {
            throw new DurableStorageConfigurationException(
                "EnableInboxProcessor requires an inbox dispatcher. " +
                "Call UseInProcessDispatch, a broker-specific Use*Dispatch extension, or RegisterDispatcher inside AddInboxModule(...).");
        }

        if (_builder.IsInboxProcessorEnabled)
        {
            _builder.ProcessorHostOptions.Validate();
            _builder.ProcessorOptions.Retry.Validate();
        }

        if (_builder.IsCleanupEnabled)
        {
            _builder.CleanupHostOptions.Validate();
        }

        var contractRegistry = configuration.GetOrCreateContext(() => new MessageContractRegistry());
        _builder.ApplyContracts(contractRegistry);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IMessageContractRegistry),
            contractRegistry));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IContractReader),
            contractRegistry));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(InboxProcessorOptions),
            _builder.ProcessorOptions));

        if (_builder.CollectPayloadEncryptor() is { } inboxEncryptor)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(IInboxPayloadProtector),
                new InboxPayloadProtector(inboxEncryptor)));
        }

        if (_builder.CollectEnvelopeOptions() is { } envelopeOptions)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(InboxEnvelopeOptions),
                envelopeOptions));
        }

        if (_builder.CollectContractResolver() is { } contractResolver)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(IMessageContractResolver),
                contractResolver));
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IInboxEnvelopeFactory),
            typeof(InboxEnvelopeFactory)));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IInbox),
            typeof(Inbox)));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(InboxCleanupHostOptions),
            _builder.CleanupHostOptions));

        var retentionCoordinator = new InboxRetentionCoordinator(_builder.CleanupHostOptions);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(InboxRetentionCoordinator),
            retentionCoordinator));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IInboxManager),
            typeof(InboxManager)));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IInboxProcessor),
            CreateInboxProcessor,
            InstanceLifetime.Transient));

        if (_builder.IsInboxProcessorEnabled)
        {
            var processorControl = new InboxProcessorControl();

            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(InboxProcessorControl),
                processorControl));

            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(IInboxProcessorControl),
                processorControl));

            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(InboxProcessorHostOptions),
                _builder.ProcessorHostOptions));

            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(InboxProcessorBackgroundService),
                typeof(InboxProcessorBackgroundService)));

            configuration.RegisterBackgroundService(typeof(InboxProcessorBackgroundService));
        }

        if (_builder.IsCleanupEnabled)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(InboxCleanupBackgroundService),
                typeof(InboxCleanupBackgroundService)));

            configuration.RegisterBackgroundService(typeof(InboxCleanupBackgroundService));
        }

        RegisterObservableMetrics(configuration);
        RegisterDiagnosticChecks(configuration);

    }

    private bool IsAlreadyDeclared(IModule subModule)
    {
        foreach (var declared in _declaredChildren)
        {
            if (ReferenceEquals(declared, subModule))
            {
                return true;
            }
        }

        return false;
    }

    private static void RegisterObservableMetrics(IModuleConfiguration configuration)
    {
        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(InboxObservableMetrics),
            static serviceProvider => new InboxObservableMetrics(serviceProvider),
            InstanceLifetime.Singleton));

        configuration.RegisterStartupTask(typeof(InboxObservableMetricsInitializer));
    }

    /// <summary>
    ///     Registers consumer-owned diagnostic probes collected by the inbox module builder.
    /// </summary>
    /// <param name="configuration">The module configuration receiving probe registrations.</param>
    /// <remarks>
    ///     Only the manifest entry is recorded. The host adapter called from AddLiteBus registers every manifest
    ///     probe in the container once, so registering it here as well would add a second descriptor.
    /// </remarks>
    private void RegisterDiagnosticChecks(IModuleConfiguration configuration)
    {
        foreach (var registration in _builder!.CollectDiagnosticChecks())
        {
            configuration.RegisterDiagnosticCheck(registration.ImplementationType, registration.Name);
        }
    }

    private static object CreateInboxProcessor(IServiceProvider services)
    {
        return InboxProcessorFactory.Create(services);
    }
}
