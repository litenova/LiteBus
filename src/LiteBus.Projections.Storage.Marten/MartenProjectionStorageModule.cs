using System;
using LiteBus.Messaging.Abstractions;
using LiteBus.Projections.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using Marten;

namespace LiteBus.Projections.Storage.Marten;

/// <summary>
///     Registers the Marten projection transaction runner inside the projection composition. The
///     application registers Marten itself with <c>AddMarten</c>; this module resolves the
///     application-owned <see cref="IDocumentStore" /> and the messaging serializer.
/// </summary>
/// <remarks>
///     <see cref="ProjectionModuleBuilderMartenExtensions.UseMartenProjections(ProjectionModuleBuilder, Action{MartenProjectionStoreOptions})" />
///     declares this module as the storage child, so the runner cannot be registered without the
///     projection axis it persists for.
/// </remarks>
public sealed class MartenProjectionStorageModule : IProjectionStorageModule
{
    private readonly MartenProjectionStoreOptions options;

    /// <summary>
    ///     Creates the module with the given projection store options.
    /// </summary>
    /// <param name="options">Projection store options passed to the transaction runner.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public MartenProjectionStorageModule(MartenProjectionStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        this.options = options;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var options = this.options;

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IProjectionTransactionRunner),
            serviceProvider => new MartenProjectionTransactionRunner(
                (IDocumentStore) (serviceProvider.GetService(typeof(IDocumentStore)) ?? throw new LiteBusDependencyResolutionException(typeof(IDocumentStore))),
                (IMessageSerializer) (serviceProvider.GetService(typeof(IMessageSerializer)) ?? throw new LiteBusDependencyResolutionException(typeof(IMessageSerializer))),
                options,
                (ProjectionOptions?) serviceProvider.GetService(typeof(ProjectionOptions)),
                (TimeProvider?) serviceProvider.GetService(typeof(TimeProvider))),
            InstanceLifetime.Singleton));
    }
}
