using System;
using System.Reflection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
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
    private readonly ProjectionRegistry _registry = new();

    /// <summary>
    ///     The execution options applied to every projection in this composition.
    /// </summary>
    private ProjectionOptions _options = new();

    /// <summary>
    ///     The single storage module owned by this projection composition.
    /// </summary>
    private IProjectionStorageModule? _storageModule;

    /// <summary>
    ///     Gets a value indicating whether read-model storage was selected explicitly.
    /// </summary>
    /// <value><see langword="true" /> when one storage module was registered.</value>
    public bool IsStorageConfigured => _storageModule is not null;

    /// <summary>
    ///     Gets the execution options currently configured for this composition.
    /// </summary>
    /// <value>The projection execution options.</value>
    public ProjectionOptions Options => _options;

    /// <summary>
    ///     Registers a pure stateless projection under one stable projection name.
    /// </summary>
    /// <typeparam name="TProjection">The projection implementation type.</typeparam>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <typeparam name="TEvent">The event type projected by this registration.</typeparam>
    /// <param name="projectionName">The stable projection name used for deduplication and diagnostics.</param>
    /// <param name="eventIdSelector">
    ///     The optional selector that extracts the durable event identifier from an event. When <see langword="null" />,
    ///     the handler reads the identifier from the execution context, which carries the outbox envelope identifier
    ///     when the event runs as an outbox dispatch.
    /// </param>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     The subscriber name recorded for per-handler outbox delivery comes from
    ///     <see cref="SubscriberNameAttribute" /> on <typeparamref name="TProjection" />, falling back to
    ///     <paramref name="projectionName" /> when the projection carries none. Immediate dispatch follows
    ///     <see cref="DispatchImmediatelyAttribute" /> on <typeparamref name="TProjection" />.
    /// </remarks>
    public ProjectionModuleBuilder RegisterStateless<TProjection, TReadModel, TKey, TEvent>(
        string projectionName,
        Func<TEvent, string>? eventIdSelector = null)
        where TProjection : class, IProjection<TReadModel, TKey, TEvent>
        where TReadModel : class
        where TKey : notnull
        where TEvent : notnull
    {
        return RegisterCore<TProjection, TEvent>(
            projectionName,
            typeof(TReadModel),
            typeof(TKey),
            isStateful: false,
            contextType: null,
            eventIdSelector);
    }

    /// <summary>
    ///     Registers a pure stateful projection under one stable projection name.
    /// </summary>
    /// <typeparam name="TProjection">The projection implementation type.</typeparam>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <typeparam name="TEvent">The event type applied by this registration.</typeparam>
    /// <param name="projectionName">The stable projection name used for deduplication and diagnostics.</param>
    /// <param name="eventIdSelector">
    ///     The optional selector that extracts the durable event identifier from an event. When <see langword="null" />,
    ///     the handler reads the identifier from the execution context, which carries the outbox envelope identifier
    ///     when the event runs as an outbox dispatch.
    /// </param>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     The subscriber name recorded for per-handler outbox delivery comes from
    ///     <see cref="SubscriberNameAttribute" /> on <typeparamref name="TProjection" />, falling back to
    ///     <paramref name="projectionName" /> when the projection carries none. Immediate dispatch follows
    ///     <see cref="DispatchImmediatelyAttribute" /> on <typeparamref name="TProjection" />.
    /// </remarks>
    public ProjectionModuleBuilder RegisterStateful<TProjection, TReadModel, TKey, TEvent>(
        string projectionName,
        Func<TEvent, string>? eventIdSelector = null)
        where TProjection : class, IStatefulProjection<TReadModel, TKey, TEvent>
        where TReadModel : class
        where TKey : notnull
        where TEvent : notnull
    {
        return RegisterCore<TProjection, TEvent>(
            projectionName,
            typeof(TReadModel),
            typeof(TKey),
            isStateful: true,
            contextType: null,
            eventIdSelector);
    }

    /// <summary>
    ///     Registers a pure enriched stateless projection under one stable projection name.
    /// </summary>
    /// <typeparam name="TProjection">The projection implementation type.</typeparam>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <typeparam name="TEvent">The event type projected by this registration.</typeparam>
    /// <typeparam name="TContext">The loaded context type supplied to the projection.</typeparam>
    /// <param name="projectionName">The stable projection name used for deduplication and diagnostics.</param>
    /// <param name="eventIdSelector">
    ///     The optional selector that extracts the durable event identifier from an event. When <see langword="null" />,
    ///     the handler reads the identifier from the execution context, which carries the outbox envelope identifier
    ///     when the event runs as an outbox dispatch.
    /// </param>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     The subscriber name recorded for per-handler outbox delivery comes from
    ///     <see cref="SubscriberNameAttribute" /> on <typeparamref name="TProjection" />, falling back to
    ///     <paramref name="projectionName" /> when the projection carries none. Immediate dispatch follows
    ///     <see cref="DispatchImmediatelyAttribute" /> on <typeparamref name="TProjection" />.
    /// </remarks>
    public ProjectionModuleBuilder RegisterEnrichedStateless<TProjection, TReadModel, TKey, TEvent, TContext>(
        string projectionName,
        Func<TEvent, string>? eventIdSelector = null)
        where TProjection : class, IEnrichedProjection<TReadModel, TKey, TEvent, TContext>
        where TReadModel : class
        where TKey : notnull
        where TEvent : notnull
    {
        return RegisterCore<TProjection, TEvent>(
            projectionName,
            typeof(TReadModel),
            typeof(TKey),
            isStateful: false,
            contextType: typeof(TContext),
            eventIdSelector);
    }

    /// <summary>
    ///     Registers a pure enriched stateful projection under one stable projection name.
    /// </summary>
    /// <typeparam name="TProjection">The projection implementation type.</typeparam>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <typeparam name="TEvent">The event type applied by this registration.</typeparam>
    /// <typeparam name="TContext">The loaded context type supplied to the projection.</typeparam>
    /// <param name="projectionName">The stable projection name used for deduplication and diagnostics.</param>
    /// <param name="eventIdSelector">
    ///     The optional selector that extracts the durable event identifier from an event. When <see langword="null" />,
    ///     the handler reads the identifier from the execution context, which carries the outbox envelope identifier
    ///     when the event runs as an outbox dispatch.
    /// </param>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     The subscriber name recorded for per-handler outbox delivery comes from
    ///     <see cref="SubscriberNameAttribute" /> on <typeparamref name="TProjection" />, falling back to
    ///     <paramref name="projectionName" /> when the projection carries none. Immediate dispatch follows
    ///     <see cref="DispatchImmediatelyAttribute" /> on <typeparamref name="TProjection" />.
    /// </remarks>
    public ProjectionModuleBuilder RegisterEnrichedStateful<TProjection, TReadModel, TKey, TEvent, TContext>(
        string projectionName,
        Func<TEvent, string>? eventIdSelector = null)
        where TProjection : class, IEnrichedStatefulProjection<TReadModel, TKey, TEvent, TContext>
        where TReadModel : class
        where TKey : notnull
        where TEvent : notnull
    {
        return RegisterCore<TProjection, TEvent>(
            projectionName,
            typeof(TReadModel),
            typeof(TKey),
            isStateful: true,
            contextType: typeof(TContext),
            eventIdSelector);
    }

    /// <summary>
    ///     Registers every concrete stateless, stateful, enriched stateless, and enriched stateful projection from the specified assembly.
    /// </summary>
    /// <param name="assembly">The assembly to scan for projection implementations.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="assembly" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     Each projection is named from <see cref="SubscriberNameAttribute" /> on the projection type, falling back
    ///     to the type name when the projection carries none. Abstract types, interfaces, and open generic
    ///     definitions are skipped because the container cannot instantiate them.
    /// </remarks>
    public ProjectionModuleBuilder RegisterFromAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        foreach (var type in AssemblyTypeScanner.GetLoadableTypes(assembly))
        {
            if (type is not { IsClass: true, IsAbstract: false } || type.IsGenericTypeDefinition)
            {
                continue;
            }

            foreach (var contract in type.GetInterfaces())
            {
                if (!TryParseProjectionContract(contract, out var isStateful, out var contextType))
                {
                    continue;
                }

                var arguments = contract.GetGenericArguments();

                SubscriberNames.ThrowIfInvalid(type);

                var name = type.GetCustomAttribute<SubscriberNameAttribute>(inherit: false)?.Name ?? type.Name;

                _registry.Register(new ProjectionDescriptor(
                    name,
                    arguments[0],
                    arguments[1],
                    arguments[2],
                    type,
                    isStateful,
                    name,
                    type.IsDefined(typeof(DispatchImmediatelyAttribute), inherit: false),
                    eventIdSelector: null,
                    contextType: contextType));
            }
        }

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

        var updated = configure(_options);
        ArgumentNullException.ThrowIfNull(updated);
        updated.Validate();

        _options = updated;
        return this;
    }

    /// <summary>
    ///     Selects the in-memory read-model store for tests and local hosts.
    /// </summary>
    /// <returns>The current builder.</returns>
    public ProjectionModuleBuilder UseInMemoryStorage()
    {
        return RegisterStorage(new InMemoryProjectionStorageModule());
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

        if (_storageModule is not null)
        {
            throw new DurableStorageConfigurationException(
                "Projection storage is already configured. Select exactly one projection storage implementation.");
        }

        _storageModule = storageModule;
        return this;
    }

    /// <summary>
    ///     Collects the configured projection registry.
    /// </summary>
    /// <returns>The registry built from configuration callbacks.</returns>
    internal ProjectionRegistry CollectRegistry()
    {
        return _registry;
    }

    /// <summary>
    ///     Collects the validated execution options.
    /// </summary>
    /// <returns>The execution options for this composition.</returns>
    internal ProjectionOptions CollectOptions()
    {
        _options.Validate();
        return _options;
    }

    /// <summary>
    ///     Collects the explicitly selected storage module.
    /// </summary>
    /// <returns>The selected storage module.</returns>
    /// <exception cref="DurableStorageConfigurationException">Thrown when no projection storage was selected.</exception>
    internal IProjectionStorageModule CollectStorageModule()
    {
        return _storageModule ?? throw new DurableStorageConfigurationException(
            "Projection storage is required. Call UseInMemoryStorage or a storage adapter method such as UseEntityFrameworkCoreStorage inside AddProjections(...).");
    }

    /// <summary>
    ///     Resolves the subscriber name recorded for one projection registration.
    /// </summary>
    /// <typeparam name="TProjection">The projection implementation type.</typeparam>
    /// <param name="projectionName">The registration name used when the projection carries no attribute.</param>
    /// <returns>The declared subscriber name, or <paramref name="projectionName" /> as the fallback.</returns>
    /// <remarks>
    ///     Validation runs before the attribute is read so an empty declared name fails composition with the same
    ///     category the outbox reports, instead of surfacing as an <see cref="ArgumentException" /> from reflection.
    /// </remarks>
    private static string ResolveSubscriberName<TProjection>(string projectionName)
    {
        SubscriberNames.ThrowIfInvalid(typeof(TProjection));

        return typeof(TProjection).GetCustomAttribute<SubscriberNameAttribute>(inherit: false)?.Name ?? projectionName;
    }

    /// <summary>
    ///     Determines whether one projection type opts into immediate dispatch.
    /// </summary>
    /// <typeparam name="TProjection">The projection implementation type.</typeparam>
    /// <returns><see langword="true" /> when the projection carries <see cref="DispatchImmediatelyAttribute" />.</returns>
    private static bool IsImmediateDispatch<TProjection>()
    {
        return typeof(TProjection).IsDefined(typeof(DispatchImmediatelyAttribute), inherit: false);
    }

    /// <summary>
    ///     Records one projection descriptor for an explicit generic registration method.
    /// </summary>
    /// <typeparam name="TProjection">The projection implementation type.</typeparam>
    /// <typeparam name="TEvent">The event type projected or applied by the registration.</typeparam>
    /// <param name="projectionName">The stable projection name used for deduplication and diagnostics.</param>
    /// <param name="readModelType">The read-model document or row type.</param>
    /// <param name="keyType">The primary key type of the read model.</param>
    /// <param name="isStateful">Whether the projection loads current state before applying an event.</param>
    /// <param name="contextType">The loaded context type for enriched projections, or <see langword="null" />.</param>
    /// <param name="eventIdSelector">The optional durable event identifier selector.</param>
    /// <returns>The current builder.</returns>
    private ProjectionModuleBuilder RegisterCore<TProjection, TEvent>(
        string projectionName,
        Type readModelType,
        Type keyType,
        bool isStateful,
        Type? contextType,
        Func<TEvent, string>? eventIdSelector)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);

        _registry.Register(new ProjectionDescriptor(
            projectionName,
            readModelType,
            keyType,
            typeof(TEvent),
            typeof(TProjection),
            isStateful,
            ResolveSubscriberName<TProjection>(projectionName),
            IsImmediateDispatch<TProjection>(),
            WrapSelector(eventIdSelector),
            contextType));
        return this;
    }

    /// <summary>
    ///     Classifies a closed interface implemented by a scanned type as one of the supported projection contracts.
    /// </summary>
    /// <param name="contract">The implemented interface to inspect.</param>
    /// <param name="isStateful">When returning <see langword="true" />, whether the contract is stateful.</param>
    /// <param name="contextType">When returning <see langword="true" />, the loaded context type for enriched contracts, or <see langword="null" />.</param>
    /// <returns><see langword="true" /> when <paramref name="contract" /> is a supported projection interface.</returns>
    private static bool TryParseProjectionContract(
        Type contract,
        out bool isStateful,
        out Type? contextType)
    {
        if (!contract.IsGenericType)
        {
            isStateful = false;
            contextType = null;
            return false;
        }

        var definition = contract.GetGenericTypeDefinition();

        if (definition == typeof(IProjection<,,>))
        {
            isStateful = false;
            contextType = null;
            return true;
        }

        if (definition == typeof(IStatefulProjection<,,>))
        {
            isStateful = true;
            contextType = null;
            return true;
        }

        if (definition == typeof(IEnrichedProjection<,,,>))
        {
            isStateful = false;
            contextType = contract.GetGenericArguments()[3];
            return true;
        }

        if (definition == typeof(IEnrichedStatefulProjection<,,,>))
        {
            isStateful = true;
            contextType = contract.GetGenericArguments()[3];
            return true;
        }

        isStateful = false;
        contextType = null;
        return false;
    }

    /// <summary>
    ///     Adapts a typed event identifier selector to the untyped shape stored on the descriptor.
    /// </summary>
    /// <typeparam name="TEvent">The event type the selector reads.</typeparam>
    /// <param name="eventIdSelector">The typed selector, or <see langword="null" /> for context resolution.</param>
    /// <returns>The untyped selector, or <see langword="null" /> when no selector was supplied.</returns>
    /// <remarks>
    ///     The cast cannot fail: the handler invokes the selector only with the registered event type.
    /// </remarks>
    private static Func<object, string>? WrapSelector<TEvent>(Func<TEvent, string>? eventIdSelector)
    {
        return eventIdSelector is null ? null : message => eventIdSelector((TEvent) message);
    }
}
