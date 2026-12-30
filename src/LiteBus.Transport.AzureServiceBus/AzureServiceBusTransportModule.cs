using System;
using Azure.Messaging.ServiceBus;
using LiteBus.Runtime.Abstractions;
using LiteBus.Transport.Abstractions;

namespace LiteBus.Transport.AzureServiceBus;

/// <summary>
///     Registers Azure Service Bus transport services implementing <see cref="ITransportPublisher" /> and
///     <see cref="IMessageConsumer" />.
/// </summary>
public sealed class AzureServiceBusTransportModule : IModule
{
    private readonly AzureServiceBusTransportOptions _options;

    /// <summary>
    ///     Creates an Azure Service Bus transport module from connection settings.
    /// </summary>
    /// <param name="options">Azure Service Bus connection settings applied to the client and consumer.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">The connection string or a diagnostic target name is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     The consumer error retry interval is not positive, the maximum interval is less than the interval, or the
    ///     diagnostic target type is not supported.
    /// </exception>
    public AzureServiceBusTransportModule(AzureServiceBusTransportOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        ArgumentException.ThrowIfNullOrWhiteSpace(_options.ConnectionString);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(
            _options.ConsumerErrorRetryInterval,
            TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(
            _options.ConsumerErrorRetryMaxInterval,
            _options.ConsumerErrorRetryInterval);
        ValidateConnectivityTarget(_options.ConnectivityCheckTarget);
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Runs first so a second transport module in the composition is refused with a message naming both modules.
        TransportMetricsRegistration.RegisterIfNeeded(configuration, "azure_service_bus", GetType());

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(AzureServiceBusTransportOptions),
            _options));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ServiceBusClient),
            static serviceProvider =>
            {
                var options = serviceProvider.GetService(typeof(AzureServiceBusTransportOptions))
                                  as AzureServiceBusTransportOptions ??
                              throw new InvalidOperationException($"{nameof(AzureServiceBusTransportOptions)} is not registered.");

                return new ServiceBusClient(options.ConnectionString, new ServiceBusClientOptions
                {
                    Identifier = options.ClientId
                });
            },
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ITransportCircuitBreakerRegistry),
            static _ => new TransportCircuitBreakerRegistry(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ITransportPublisher),
            typeof(AzureServiceBusPublisher),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IMessageConsumer),
            static serviceProvider =>
            {
                var client = serviceProvider.GetService(typeof(ServiceBusClient)) as ServiceBusClient ??
                             throw new InvalidOperationException($"{nameof(ServiceBusClient)} is not registered.");

                var options = serviceProvider.GetService(typeof(AzureServiceBusTransportOptions))
                                  as AzureServiceBusTransportOptions ??
                              throw new InvalidOperationException($"{nameof(AzureServiceBusTransportOptions)} is not registered.");

                return new AzureServiceBusConsumer(client, options);
            },
            InstanceLifetime.Transient));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(AzureServiceBusConnectivityDiagnosticCheck),
            typeof(AzureServiceBusConnectivityDiagnosticCheck),
            InstanceLifetime.Singleton));

        configuration.RegisterDiagnosticCheck(
            typeof(AzureServiceBusConnectivityDiagnosticCheck),
            "transport.azure_service_bus.connectivity");
    }

    private static void ValidateConnectivityTarget(AzureServiceBusDiagnosticTarget? target)
    {
        switch (target)
        {
            case null:
                return;
            case AzureServiceBusQueueDiagnosticTarget queue:
                ArgumentException.ThrowIfNullOrWhiteSpace(queue.QueueName);
                return;
            case AzureServiceBusSubscriptionDiagnosticTarget subscription:
                ArgumentException.ThrowIfNullOrWhiteSpace(subscription.TopicName);
                ArgumentException.ThrowIfNullOrWhiteSpace(subscription.SubscriptionName);
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(target), target, "Unsupported diagnostic target.");
        }
    }
}
