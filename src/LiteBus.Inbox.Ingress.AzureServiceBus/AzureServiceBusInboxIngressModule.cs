using System;
using System.Linq;
using LiteBus.Inbox;
using LiteBus.Inbox.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Transport.AzureServiceBus;

namespace LiteBus.Inbox.Ingress.AzureServiceBus;

/// <summary>
///     Registers Azure Service Bus inbox ingress services. Requires <see cref="InboxModule" /> and
///     <see cref="AzureServiceBusTransportModule" />.
/// </summary>
public sealed class AzureServiceBusInboxIngressModule :
    IInboxIngressModule,
    IRequires<InboxModule>,
    IRequires<AzureServiceBusTransportModule>
{
    private readonly AzureServiceBusInboxIngressModuleBuilder _moduleBuilder;

    /// <summary>
    ///     Creates a module that registers Azure Service Bus inbox ingress services from <paramref name="builder" />.
    /// </summary>
    /// <param name="builder">The Azure Service Bus ingress configuration action applied to the module builder.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    public AzureServiceBusInboxIngressModule(Action<AzureServiceBusInboxIngressModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _moduleBuilder = new AzureServiceBusInboxIngressModuleBuilder();
        builder(_moduleBuilder);
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = _moduleBuilder;

        var options = moduleBuilder.Options ??
                      throw new DurableStorageConfigurationException(
                          $"{nameof(AzureServiceBusInboxIngressOptions)} must be configured before registering Azure Service Bus inbox ingress.");

        if (string.IsNullOrWhiteSpace(options.Destination))
        {
            throw new DurableStorageConfigurationException(
                $"{nameof(AzureServiceBusInboxIngressOptions.Destination)} must be configured before registering Azure Service Bus inbox ingress.");
        }

        options.Safety.Validate();
        IngressAdapterOptionsValidator.ValidatePrefetchCount(options.PrefetchCount);
        IngressAdapterOptionsValidator.ValidateMaxConcurrentCalls(options.MaxConcurrentCalls);

        var ingressOptions = new TransportInboxIngressOptions
        {
            Destination = options.Destination,
            SubscriptionName = options.SubscriptionName,
            PrefetchCount = options.PrefetchCount,
            MaxConcurrentCalls = options.MaxConcurrentCalls,
            RequeueOnFailure = options.RequeueOnFailure,
            Safety = options.Safety
        };

        configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(TransportInboxIngressOptions), ingressOptions));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(TransportInboxIngressHandler),
            typeof(TransportInboxIngressHandler)));

        if (moduleBuilder.EnableIngressConsumer)
        {
            moduleBuilder.HostOptions.Validate();

            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(TransportInboxIngressHostOptions),
                moduleBuilder.HostOptions));

            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(TransportInboxIngressConsumer),
                typeof(TransportInboxIngressConsumer)));

            configuration.RegisterBackgroundService(typeof(TransportInboxIngressConsumer));
        }

    }
}
