using System;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Outbox.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Transport.Abstractions;

namespace LiteBus.Outbox.Dispatch;

/// <summary>
///     Registers <see cref="TransportOutboxDispatcher" /> against a required transport module.
/// </summary>
/// <typeparam name="TTransportModule">The transport module that must build before the dispatcher.</typeparam>
public sealed class TransportOutboxDispatchModule<TTransportModule> :
    IOutboxDispatcherModule,
    IRequires<TTransportModule>
    where TTransportModule : class, IModule
{
    /// <inheritdoc />
    public ProcessorHookFailurePolicy DefaultHookFailurePolicy =>
        ProcessorHookFailurePolicy.CompleteDespiteHookFailure;

    /// <inheritdoc />
    public bool PublishesFullEventPerEnvelope => true;

    private readonly TransportOutboxDispatcherOptions _options;

    /// <summary>
    ///     Creates a <see cref="TransportOutboxDispatchModule{TTransportModule}" /> from the supplied dispatcher
    ///     <paramref name="options" />.
    /// </summary>
    /// <param name="options">Dispatcher options configured by the application.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public TransportOutboxDispatchModule(TransportOutboxDispatcherOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(TransportOutboxDispatcherOptions),
            _options));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IOutboxDispatcher),
            typeof(TransportOutboxDispatcher)));

        if (_options.TenantRoutingStrategy is { } tenantRoutingStrategy)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(ITenantRoutingStrategy),
                tenantRoutingStrategy));
        }
    }
}
