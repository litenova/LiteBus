using System;
using System.Linq;
using LiteBus.Inbox;
using LiteBus.Inbox.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Transport.InMemory;

namespace LiteBus.Inbox.Ingress.InMemory;

/// <summary>
///     Registers in-memory inbox ingress services. Requires <see cref="InboxModule" /> and <see cref="InMemoryTransportModule" />.
/// </summary>
public sealed class InMemoryInboxIngressModule :
    IInboxIngressModule,
    IRequires<InboxModule>,
    IRequires<InMemoryTransportModule>
{
    private readonly InMemoryInboxIngressModuleBuilder _moduleBuilder;

    /// <summary>
    ///     Creates a module that registers in-memory inbox ingress services from <paramref name="builder" />.
    /// </summary>
    /// <param name="builder">The in-memory ingress configuration action applied to the module builder.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    public InMemoryInboxIngressModule(Action<InMemoryInboxIngressModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _moduleBuilder = new InMemoryInboxIngressModuleBuilder();
        builder(_moduleBuilder);
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = _moduleBuilder;

        var options = moduleBuilder.Options;

        if (string.IsNullOrWhiteSpace(options.Destination))
        {
            throw new DurableStorageConfigurationException(
                $"{nameof(InMemoryInboxIngressOptions.Destination)} must be configured before registering in-memory inbox ingress.");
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
