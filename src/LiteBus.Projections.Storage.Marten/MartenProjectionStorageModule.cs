using System;
using LiteBus.Messaging.Abstractions;
using LiteBus.Projections.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using Marten;

namespace LiteBus.Projections.Storage.Marten;

/// <summary>
///     Module for registering the Marten projection transaction runner.
/// </summary>
/// <remarks>
///     Declared as the storage child of <see cref="ProjectionModule" /> through
///     <see cref="ProjectionModuleBuilderMartenExtensions.UseMartenProjections(ProjectionModuleBuilder, Action{MartenProjectionStoreOptions})" />, so the runner is composed inside
///     the projection composition and cannot be registered without the axis it persists. The application
///     registers Marten itself with <c>AddMarten</c>; this module only resolves the application-owned
///     <see cref="IDocumentStore" /> and the messaging serializer, options, and <see cref="TimeProvider" />.
/// </remarks>
public sealed class MartenProjectionStorageModule : IProjectionStorageModule
{
    /// <summary>
    ///     The projection store configuration captured at registration time.
    /// </summary>
    private readonly MartenProjectionStoreOptions options;

    /// <summary>
    ///     Initializes a new instance of the <see cref="MartenProjectionStorageModule" /> class.
    /// </summary>
    /// <param name="options">The projection store configuration.</param>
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
