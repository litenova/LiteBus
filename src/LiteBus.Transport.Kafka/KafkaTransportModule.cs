using System;
using Confluent.Kafka;
using LiteBus.Runtime.Abstractions;
using LiteBus.Transport.Abstractions;

namespace LiteBus.Transport.Kafka;

/// <summary>
///     Registers Kafka transport services implementing <see cref="ITransportPublisher" /> and
///     <see cref="IMessageConsumer" />.
/// </summary>
public sealed class KafkaTransportModule : IModule
{
    private readonly KafkaTransportOptions _options;

    /// <summary>
    ///     Creates a Kafka transport module from connection settings.
    /// </summary>
    /// <param name="options">Kafka connection settings applied to the producer, consumer, and admin client.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">The bootstrap servers or consumer group identifier is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     A timeout, seek backoff, or message send retry value is not positive, the maximum seek backoff is less
    ///     than the initial value, or the seek backoff multiplier is not finite or is less than 1.
    /// </exception>
    public KafkaTransportModule(KafkaTransportOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        ArgumentException.ThrowIfNullOrWhiteSpace(_options.BootstrapServers);
        ArgumentException.ThrowIfNullOrWhiteSpace(_options.ConsumerGroupId);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(
            _options.ConnectivityCheckTimeout,
            TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.SeekFailureBackoffInitial, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(
            _options.SeekFailureBackoffMax,
            _options.SeekFailureBackoffInitial);

        if (!double.IsFinite(_options.SeekFailureBackoffMultiplier) || _options.SeekFailureBackoffMultiplier < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.SeekFailureBackoffMultiplier,
                "The seek failure backoff multiplier must be finite and at least one.");
        }

        if (_options.MessageTimeoutMs is not null)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.MessageTimeoutMs.Value, 0);
        }

        if (_options.MessageSendMaxRetries is not null)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.MessageSendMaxRetries.Value, 0);
        }

        if (_options.SocketTimeoutMs is not null)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.SocketTimeoutMs.Value, 0);
        }
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Runs first so a second transport module in the composition is refused with a message naming both modules.
        TransportMetricsRegistration.RegisterIfNeeded(configuration, "kafka", GetType());

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(KafkaTransportOptions),
            _options));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(KafkaProducerOwner),
            static serviceProvider =>
            {
                var options = serviceProvider.GetService(typeof(KafkaTransportOptions))
                                  as KafkaTransportOptions ??
                              throw new InvalidOperationException($"{nameof(KafkaTransportOptions)} is not registered.");

                return new KafkaProducerOwner(options);
            },
            InstanceLifetime.Singleton));

        // Transient so each KafkaConsumer owns one client: the Confluent consumer holds single-subscription
        // state and is not thread-safe, so sharing one client across consumers replaces subscriptions.
        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IConsumer<string, byte[]>),
            static serviceProvider =>
            {
                var options = serviceProvider.GetService(typeof(KafkaTransportOptions))
                                  as KafkaTransportOptions ??
                              throw new InvalidOperationException($"{nameof(KafkaTransportOptions)} is not registered.");

                var config = new ConsumerConfig
                {
                    BootstrapServers = options.BootstrapServers,
                    ClientId = options.ClientId,
                    GroupId = options.ConsumerGroupId,
                    EnableAutoCommit = false,
                    AutoOffsetReset = AutoOffsetReset.Earliest
                };

                return new ConsumerBuilder<string, byte[]>(config).Build();
            },
            InstanceLifetime.Transient));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ITransportCircuitBreakerRegistry),
            static _ => new TransportCircuitBreakerRegistry(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IAdminClient),
            static serviceProvider =>
            {
                var options = serviceProvider.GetService(typeof(KafkaTransportOptions))
                                  as KafkaTransportOptions ??
                              throw new InvalidOperationException($"{nameof(KafkaTransportOptions)} is not registered.");

                return new AdminClientBuilder(new AdminClientConfig
                {
                    BootstrapServers = options.BootstrapServers,
                    ClientId = options.ClientId
                }).Build();
            },
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ITransportPublisher),
            static serviceProvider =>
            {
                var owner = serviceProvider.GetService(typeof(KafkaProducerOwner))
                                as KafkaProducerOwner ??
                            throw new InvalidOperationException($"{nameof(KafkaProducerOwner)} is not registered.");
                var circuitBreakerRegistry = serviceProvider.GetService(typeof(ITransportCircuitBreakerRegistry))
                                                 as ITransportCircuitBreakerRegistry ??
                                             throw new InvalidOperationException($"{nameof(ITransportCircuitBreakerRegistry)} is not registered.");

                return new KafkaPublisher(owner, circuitBreakerRegistry);
            },
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IMessageConsumer),
            typeof(KafkaConsumer),
            InstanceLifetime.Transient));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(KafkaConnectivityDiagnosticCheck),
            typeof(KafkaConnectivityDiagnosticCheck),
            InstanceLifetime.Singleton));

        configuration.RegisterDiagnosticCheck(
            typeof(KafkaConnectivityDiagnosticCheck),
            "transport.kafka.connectivity");
    }
}
