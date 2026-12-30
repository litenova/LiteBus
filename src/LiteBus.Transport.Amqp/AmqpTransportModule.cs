using System;
using LiteBus.Runtime.Abstractions;
using LiteBus.Transport.Abstractions;

namespace LiteBus.Transport.Amqp;

/// <summary>
///     Registers AMQP transport services implementing <see cref="ITransportPublisher" /> and
///     <see cref="IMessageConsumer" />.
/// </summary>
/// <example>
///     Register the AMQP transport at composition:
///     <code>
///         builder.AddAmqpTransport(new AmqpConnectionOptions());
///     </code>
/// </example>
public sealed class AmqpTransportModule : IModule
{
    private readonly AmqpConnectionOptions _options;

    /// <summary>
    ///     Creates an AMQP transport module from validated connection options.
    /// </summary>
    /// <param name="options">Connection settings configured by the application.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="options" /> is <see langword="null" />, its circuit breaker setting is
    ///     <see langword="null" />, or its user name or password is <see langword="null" /> when no URI is set.
    /// </exception>
    /// <exception cref="ArgumentException">A required connection setting is blank or the URI is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A numeric or duration setting is outside its valid range.</exception>
    public AmqpTransportModule(AmqpConnectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ValidateOptions(options);
        _options = options;
    }

    private static void ValidateOptions(AmqpConnectionOptions options)
    {
        if (options.Uri is null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(options.HostName);
            ArgumentOutOfRangeException.ThrowIfLessThan(options.Port, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(options.Port, ushort.MaxValue);
            ArgumentException.ThrowIfNullOrWhiteSpace(options.VirtualHost);
            ArgumentNullException.ThrowIfNull(options.UserName);
            ArgumentNullException.ThrowIfNull(options.Password);
        }
        else if (!options.Uri.IsAbsoluteUri ||
                 options.Uri.Scheme is not "amqp" and not "amqps" ||
                 string.IsNullOrWhiteSpace(options.Uri.Host))
        {
            throw new ArgumentException(
                "The AMQP URI must be absolute, use the amqp or amqps scheme, and include a host.",
                nameof(options));
        }

        if (options.AutomaticRecoveryEnabled)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.NetworkRecoveryInterval, TimeSpan.Zero);
        }

        ArgumentNullException.ThrowIfNull(options.CircuitBreaker);
        ArgumentOutOfRangeException.ThrowIfNegative(options.CircuitBreaker.FailureThreshold);

        if (options.CircuitBreaker.FailureThreshold > 0)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(
                options.CircuitBreaker.BreakDuration,
                TimeSpan.Zero);
        }
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Runs first so a second transport module in the composition is refused with a message naming both modules.
        TransportMetricsRegistration.RegisterIfNeeded(configuration, "amqp", GetType());

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(AmqpConnectionOptions),
            _options));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IAmqpConnectionManager),
            typeof(AmqpConnectionManager),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ITransportCircuitBreakerRegistry),
            static serviceProvider =>
            {
                var options = serviceProvider.GetService(typeof(AmqpConnectionOptions)) as AmqpConnectionOptions ??
                              throw new InvalidOperationException("AmqpConnectionOptions is not registered.");

                return new TransportCircuitBreakerRegistry(options.CircuitBreaker.ToTransportOptions());
            },
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ITransportPublisher),
            typeof(AmqpPublisher),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IMessageConsumer),
            typeof(AmqpConsumer)));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IAmqpPublisher),
            typeof(AmqpPublisher)));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IAmqpConsumer),
            typeof(AmqpConsumer)));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(AmqpConnectivityDiagnosticCheck),
            typeof(AmqpConnectivityDiagnosticCheck),
            InstanceLifetime.Singleton));

        configuration.RegisterDiagnosticCheck(typeof(AmqpConnectivityDiagnosticCheck), "transport.amqp.connectivity");
    }
}
