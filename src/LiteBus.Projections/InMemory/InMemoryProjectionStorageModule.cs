using System;
using LiteBus.Projections.Abstractions;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Projections;

/// <summary>
///     Registers the in-memory projection store and transaction runner for tests and local hosts.
/// </summary>
public sealed class InMemoryProjectionStorageModule : IProjectionStorageModule
{
    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(InMemoryProjectionStore),
            typeof(InMemoryProjectionStore),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IProjectionTransactionRunner),
            static services => new InMemoryProjectionRunner(
                (InMemoryProjectionStore) services.GetService(typeof(InMemoryProjectionStore))!,
                (ProjectionOptions?) services.GetService(typeof(ProjectionOptions))),
            InstanceLifetime.Singleton));
    }
}
