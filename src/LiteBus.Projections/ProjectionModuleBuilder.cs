using System;
using LiteBus.Events.Abstractions;
using LiteBus.Projections.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Projections;

/// <summary>
///     Configures projection registrations, execution options, and read-model storage for one projection composition.
/// </summary>
public sealed class ProjectionModuleBuilder
{
    /// <summary>
    ///     The projection registry populated by configuration callbacks.
    /// </summary>
    private readonly ProjectionRegistry registry = new();

    /// <summary>
    ///     The execution options applied to every projection in this composition.
    /// </summary>
    private ProjectionOptions options = new();

    /// <summary>
    ///     The single storage module owned by this projection composition.
    /// </summary>
    private IProjectionStorageModule? storageModule;

    /// <summary>
    ///     Gets a value indicating whether read-model storage was selected explicitly.
    /// </summary>
    /// <value><see langword="true" /> when one storage module was registered.</value>
    public bool IsStorageConfigured => this.storageModule is not null;

    /// <summary>
    ///     Gets the execution options currently configured for this composition.
    /// </summary>
    /// <value>The projection execution options.</value>
    public ProjectionOptions Options => this.options;

    /// <summary>
    ///     Registers a pure stateless projection under one stable projection name.
    /// </summary>
    /// <typeparam name="TProjection">The projection implementation type.</typeparam>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <typeparam name="TEvent">The event type projected by this registration.</typeparam>
    /// <param name="projectionName">The stable projection name used for deduplication and diagnostics.</param>
    /// <returns>The current builder.</returns>
    public ProjectionModuleBuilder RegisterStateless<TProjection, TReadModel, TKey, TEvent>(string projectionName)
        where TProjection : class, IProjection<TReadModel, TKey, TEvent>
        where TReadModel : class
        where TKey : notnull
        where TEvent : IEvent
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);

        this.registry.Register(new ProjectionDescriptor(
            projectionName,
            typeof(TReadModel),
            typeof(TKey),
            typeof(TEvent),
            typeof(TProjection),
            isStateful: false));
        return this;
    }

    /// <summary>
    ///     Registers a pure stateful projection under one stable projection name.
    /// </summary>
    /// <typeparam name="TProjection">The projection implementation type.</typeparam>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <typeparam name="TEvent">The event type applied by this registration.</typeparam>
    /// <param name="projectionName">The stable projection name used for deduplication and diagnostics.</param>
    /// <returns>The current builder.</returns>
    public ProjectionModuleBuilder RegisterStateful<TProjection, TReadModel, TKey, TEvent>(string projectionName)
        where TProjection : class, IStatefulProjection<TReadModel, TKey, TEvent>
        where TReadModel : class
        where TKey : notnull
        where TEvent : IEvent
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);

        this.registry.Register(new ProjectionDescriptor(
            projectionName,
            typeof(TReadModel),
            typeof(TKey),
            typeof(TEvent),
            typeof(TProjection),
            isStateful: true));
        return this;
    }

    /// <summary>
    ///     Replaces the execution options for this composition.
    /// </summary>
    /// <param name="configure">The callback that derives the new options from the current ones.</param>
    /// <returns>The current builder.</returns>
    public ProjectionModuleBuilder ConfigureOptions(Func<ProjectionOptions, ProjectionOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);

        var updated = configure(this.options);
        ArgumentNullException.ThrowIfNull(updated);
        updated.Validate();

        this.options = updated;
        return this;
    }

    /// <summary>
    ///     Selects the in-memory read-model store for tests and local hosts.
    /// </summary>
    /// <returns>The current builder.</returns>
    public ProjectionModuleBuilder UseInMemoryStorage()
    {
        return this.RegisterStorage(new InMemoryProjectionStorageModule());
    }

    /// <summary>
    ///     Registers the single storage module owned by this projection composition.
    /// </summary>
    /// <param name="storageModule">The projection storage module.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="DurableStorageConfigurationException">Thrown when storage was already selected.</exception>
    public ProjectionModuleBuilder RegisterStorage(IProjectionStorageModule storageModule)
    {
        ArgumentNullException.ThrowIfNull(storageModule);

        if (this.storageModule is not null)
        {
            throw new DurableStorageConfigurationException(
                "Projection storage is already configured. Select exactly one projection storage implementation.");
        }

        this.storageModule = storageModule;
        return this;
    }

    /// <summary>
    ///     Collects the configured projection registry.
    /// </summary>
    /// <returns>The registry built from configuration callbacks.</returns>
    internal ProjectionRegistry CollectRegistry()
    {
        return this.registry;
    }

    /// <summary>
    ///     Collects the validated execution options.
    /// </summary>
    /// <returns>The execution options for this composition.</returns>
    internal ProjectionOptions CollectOptions()
    {
        this.options.Validate();
        return this.options;
    }

    /// <summary>
    ///     Collects the explicitly selected storage module.
    /// </summary>
    /// <returns>The selected storage module.</returns>
    /// <exception cref="DurableStorageConfigurationException">Thrown when no projection storage was selected.</exception>
    internal IProjectionStorageModule CollectStorageModule()
    {
        return this.storageModule ?? throw new DurableStorageConfigurationException(
            "Projection storage is required. Call UseInMemoryStorage or a storage adapter method such as UsePostgreSqlStorage inside EnableProjections(...).");
    }
}
