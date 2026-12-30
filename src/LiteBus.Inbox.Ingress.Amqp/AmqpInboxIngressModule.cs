using System;
using LiteBus.Inbox;
using LiteBus.Inbox.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Transport.Amqp;

namespace LiteBus.Inbox.Ingress.Amqp;

/// <summary>
///     Registers AMQP inbox ingress services. Requires <see cref="InboxModule" /> and <see cref="AmqpTransportModule" />.
/// </summary>
public sealed class AmqpInboxIngressModule :
    IInboxIngressModule,
    IRequires<InboxModule>,
    IRequires<AmqpTransportModule>
{
    private readonly AmqpInboxIngressModuleBuilder _moduleBuilder;

    /// <summary>
    ///     Creates a module that registers AMQP inbox ingress services from <paramref name="builder" />.
    /// </summary>
    /// <param name="builder">The AMQP ingress configuration action applied to the module builder.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    public AmqpInboxIngressModule(Action<AmqpInboxIngressModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _moduleBuilder = new AmqpInboxIngressModuleBuilder();
        builder(_moduleBuilder);
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = _moduleBuilder;

        var options = moduleBuilder.Options;

        if (string.IsNullOrWhiteSpace(options.QueueName))
        {
            throw new DurableStorageConfigurationException(
                $"{nameof(AmqpInboxIngressOptions.QueueName)} must be configured before registering AMQP inbox ingress.");
        }

        options.Safety.Validate();

        var ingressOptions = new TransportInboxIngressOptions
        {
            Destination = options.QueueName,
            PrefetchCount = options.PrefetchCount,
            DeclareDestination = options.DeclareQueue,
            DurableDestination = options.DurableQueue,
            RequeueOnFailure = options.RequeueOnFailure,
            Safety = options.Safety
        };

        configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(AmqpInboxIngressOptions), options));
        configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(TransportInboxIngressOptions), ingressOptions));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(TransportInboxIngressHandler),
            typeof(TransportInboxIngressHandler)));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(AmqpInboxIngressHandler),
            typeof(AmqpInboxIngressHandler)));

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
