using System;
using System.Linq;
using LiteBus.Inbox;
using LiteBus.Inbox.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Transport.AwsSqs;

namespace LiteBus.Inbox.Ingress.AwsSqs;

/// <summary>
///     Registers AWS SQS inbox ingress services. Requires <see cref="InboxModule" /> and <see cref="AwsSqsTransportModule" />.
/// </summary>
public sealed class AwsSqsInboxIngressModule :
    IInboxIngressModule,
    IRequires<InboxModule>,
    IRequires<AwsSqsTransportModule>
{
    private readonly AwsSqsInboxIngressModuleBuilder _moduleBuilder;

    /// <summary>
    ///     Creates a module that registers AWS SQS inbox ingress services from <paramref name="builder" />.
    /// </summary>
    /// <param name="builder">The AWS SQS ingress configuration action applied to the module builder.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    public AwsSqsInboxIngressModule(Action<AwsSqsInboxIngressModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _moduleBuilder = new AwsSqsInboxIngressModuleBuilder();
        builder(_moduleBuilder);
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = _moduleBuilder;

        var options = moduleBuilder.Options ??
                      throw new DurableStorageConfigurationException(
                          $"{nameof(AwsSqsInboxIngressOptions)} must be configured before registering AWS SQS inbox ingress.");

        if (string.IsNullOrWhiteSpace(options.Destination))
        {
            throw new DurableStorageConfigurationException(
                $"{nameof(AwsSqsInboxIngressOptions.Destination)} must be configured before registering AWS SQS inbox ingress.");
        }

        options.Safety.Validate();
        IngressAdapterOptionsValidator.ValidateReceiveBatchSize(options.ReceiveBatchSize);

        var ingressOptions = new TransportInboxIngressOptions
        {
            Destination = options.Destination,
            ReceiveBatchSize = options.ReceiveBatchSize,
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
