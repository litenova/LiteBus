using System;
using System.Linq;
using LiteBus.Inbox;
using LiteBus.Inbox.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Transport.Kafka;

namespace LiteBus.Inbox.Ingress.Kafka;

/// <summary>
///     Registers Kafka inbox ingress services for one Kafka destination.
/// </summary>
public sealed class KafkaInboxIngressModule :
    IInboxIngressModule,
    IRequires<InboxModule>,
    IRequires<KafkaTransportModule>
{
    private readonly KafkaInboxIngressModuleBuilder _moduleBuilder;

    /// <summary>
    ///     Creates a Kafka inbox ingress module from the supplied configuration action.
    /// </summary>
    /// <param name="builder">Configures the Kafka inbox ingress module builder.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    public KafkaInboxIngressModule(Action<KafkaInboxIngressModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _moduleBuilder = new KafkaInboxIngressModuleBuilder();
        builder(_moduleBuilder);
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = _moduleBuilder;

        var options = moduleBuilder.Options ??
                      throw new DurableStorageConfigurationException(
                          $"{nameof(KafkaInboxIngressOptions)} must be configured before registering Kafka inbox ingress.");

        if (string.IsNullOrWhiteSpace(options.Destination))
        {
            throw new DurableStorageConfigurationException(
                $"{nameof(KafkaInboxIngressOptions.Destination)} must be configured before registering Kafka inbox ingress.");
        }

        options.Safety.Validate();

        var ingressOptions = new TransportInboxIngressOptions
        {
            Destination = options.Destination,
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
