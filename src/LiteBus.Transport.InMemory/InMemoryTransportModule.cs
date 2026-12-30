using System;
using LiteBus.Runtime.Abstractions;
using LiteBus.Transport.Abstractions;

namespace LiteBus.Transport.InMemory;

/// <summary>
///     Registers in-memory transport services implementing <see cref="ITransportPublisher" /> and
///     <see cref="IMessageConsumer" />.
/// </summary>
public sealed class InMemoryTransportModule : IModule
{
    private readonly InMemoryTransportOptions _options;

    /// <summary>
    ///     Creates an in-memory transport module with default options.
    /// </summary>
    public InMemoryTransportModule()
        : this(new InMemoryTransportOptions())
    {
    }

    /// <summary>
    ///     Creates an in-memory transport module from process-local transport settings.
    /// </summary>
    /// <param name="options">Process-local transport settings supplying the destination capacity.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The destination capacity is less than 1.</exception>
    public InMemoryTransportModule(InMemoryTransportOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.DestinationCapacity, 1);
        _options = options;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Runs first so a second transport module in the composition is refused with a message naming both modules.
        TransportMetricsRegistration.RegisterIfNeeded(configuration, "inmemory", GetType());

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(InMemoryTransportOptions),
            _options));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(InMemoryTransportBroker),
            static serviceProvider =>
            {
                var options = serviceProvider.GetService(typeof(InMemoryTransportOptions))
                                  as InMemoryTransportOptions ??
                              throw new InvalidOperationException(
                                  $"{nameof(InMemoryTransportOptions)} is not registered.");

                return new InMemoryTransportBroker(options);
            },
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ITransportCircuitBreakerRegistry),
            static _ => new TransportCircuitBreakerRegistry(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ITransportPublisher),
            typeof(InMemoryPublisher),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IMessageConsumer),
            typeof(InMemoryConsumer)));

    }
}
