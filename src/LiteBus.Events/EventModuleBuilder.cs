using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using LiteBus.Events.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Events;

/// <summary>
///     Registers event types and contracts for the event axis.
/// </summary>
/// <example>
///     Register the order placed event handler:
///     <code><![CDATA[
///         events.Register<OrderPlacedEventHandler>();
///     ]]></code>
/// </example>
public sealed class EventModuleBuilder
{
    private static readonly HashSet<Type> HandlerContracts =
    [
        typeof(IEventHandler<>),
        typeof(IEventPreHandler),
        typeof(IEventPreHandler<>),
        typeof(IEventGuard<>),
        typeof(IEventValidator<>),
        typeof(IEventShortcut<>),
        typeof(IEventPostHandler),
        typeof(IEventPostHandler<>),
        typeof(IEventErrorHandler),
        typeof(IEventErrorHandler<>),
        typeof(IEventCompletionHandler),
        typeof(IEventCompletionHandler<>)
    ];

    private readonly IMessageRegistry _messageRegistry;

    /// <summary>
    ///     Registers event types immediately on the shared message registry.
    /// </summary>
    /// <param name="messageRegistry">Receives each event registration immediately.</param>
    /// <param name="contracts">Collects persisted event contract registrations.</param>
    /// <exception cref="ArgumentNullException"><paramref name="contracts" /> is <see langword="null" />.</exception>
    public EventModuleBuilder(IMessageRegistry messageRegistry, IContractWriter contracts)
    {
        _messageRegistry = messageRegistry;
        ArgumentNullException.ThrowIfNull(contracts);
        Contracts = contracts;
    }

    /// <summary>
    ///     Contract writer for persisted event contracts.
    /// </summary>
    public IContractWriter Contracts { get; }

    /// <summary>
    ///     Gets a value indicating whether distinct simple handler names across assemblies are required for event
    ///     handlers.
    /// </summary>
    internal bool DistinctHandlerSimpleNamesRequired { get; private set; }

    /// <summary>
    ///     Registers an event type for the message registry.
    /// </summary>
    /// <typeparam name="T">The event or event handler type to register.</typeparam>
    /// <returns>This builder.</returns>
    /// <exception cref="LiteBusNotSupportedException"><typeparamref name="T" /> is not an event construct.</exception>
    public EventModuleBuilder Register<T>()
    {
        return Register(typeof(T));
    }

    /// <summary>
    ///     Registers an event type for the message registry.
    /// </summary>
    /// <param name="type">The event or event handler type to register.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="type" /> is <see langword="null" />.</exception>
    /// <exception cref="LiteBusNotSupportedException">The type is not an event construct.</exception>
    public EventModuleBuilder Register(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (!IsEventConstruct(type))
        {
            throw new LiteBusNotSupportedException($"The given type '{type.Name}' is not an event construct and cannot be registered.");
        }

        _messageRegistry.Register(type);
        return this;
    }

    /// <summary>
    ///     Registers all concrete event and event handler types from the specified assembly.
    /// </summary>
    /// <param name="assembly">The assembly from which to register event types.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="assembly" /> is <see langword="null" />.</exception>
    public EventModuleBuilder RegisterFromAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var candidates = AssemblyTypeScanner.GetLoadableTypes(assembly)
            .Where(static type => type is { IsClass: true, IsAbstract: false })
            .ToList();

        var pocoEventTypes = CollectPocoEventTypes(candidates);

        foreach (var registrableEventConstruct in candidates.Where(type => IsEventConstruct(type) || DeclaresFor(type, pocoEventTypes)))
        {
            _messageRegistry.RegisterFromScan(registrableEventConstruct);
        }

        return this;
    }

    /// <summary>
    ///     Requires main event handlers for the same event across distinct assemblies to have distinct simple type
    ///     names unless explicitly disambiguated with <see cref="SubscriberNameAttribute" />.
    /// </summary>
    /// <returns>This builder.</returns>
    /// <remarks>
    ///     <para>
    ///         The compile-time analyzer <c>LB1012</c> inspects only public handler types from referenced assemblies
    ///         without <c>InternalsVisibleTo</c>. Modular monoliths whose handlers are <see langword="internal" />
    ///         can enable this check so startup composition fails fast when a handler is moved between modules and
    ///         the old copy is left behind.
    ///     </para>
    /// </remarks>
    public EventModuleBuilder RequireDistinctHandlerSimpleNames()
    {
        DistinctHandlerSimpleNamesRequired = true;
        return this;
    }

    /// <summary>
    ///     Collects the unmarked message types the assembly handles as events.
    /// </summary>
    /// <param name="candidates">The concrete types found in the assembly being scanned.</param>
    /// <returns>The set of message types named by an <see cref="IEventHandler{TEvent}" /> that do not implement <see cref="IEvent" />.</returns>
    /// <remarks>
    ///     A type with no LiteBus marker is an event because something handles it as one. That is the only evidence
    ///     available for a POCO event, and it is the same evidence the handler registration itself relies on.
    /// </remarks>
    private static HashSet<Type> CollectPocoEventTypes(IEnumerable<Type> candidates)
    {
        var pocoEventTypes = new HashSet<Type>();

        foreach (var contract in candidates.SelectMany(static type => type.GetInterfaces()))
        {
            if (!contract.IsGenericType || contract.GetGenericTypeDefinition() != typeof(IEventHandler<>))
            {
                continue;
            }

            var eventType = contract.GetGenericArguments()[0];

            if (!typeof(IEvent).IsAssignableFrom(eventType))
            {
                pocoEventTypes.Add(eventType);
            }
        }

        return pocoEventTypes;
    }

    /// <summary>
    ///     Determines whether a type declares metadata for one of the assembly's unmarked event types.
    /// </summary>
    /// <param name="type">The candidate type.</param>
    /// <param name="pocoEventTypes">The unmarked event types the assembly handles.</param>
    /// <returns><see langword="true" /> when the type is a message definition over one of those events.</returns>
    /// <remarks>
    ///     Without this, a POCO event can be handled, guarded and validated but cannot carry a declaration, so the
    ///     axis would accept the handler and reject the audit or idempotency metadata that belongs beside it.
    /// </remarks>
    private static bool DeclaresFor(Type type, HashSet<Type> pocoEventTypes)
    {
        if (pocoEventTypes.Count == 0)
        {
            return false;
        }

        return type.GetInterfaces().Any(contract =>
        {
            if (!contract.IsGenericType)
            {
                return false;
            }

            var contractDefinition = contract.GetGenericTypeDefinition();

            return (contractDefinition == typeof(IMessageDefinition<,>) || contractDefinition == typeof(IMessageDefinition<>))
                   && pocoEventTypes.Contains(contract.GetGenericArguments()[0]);
        });
    }

    /// <summary>
    ///     Determines whether a type is an event message or implements an event handler contract.
    /// </summary>
    /// <param name="type">The candidate type.</param>
    /// <returns><see langword="true" /> when the type belongs to the event axis; otherwise, <see langword="false" />.</returns>
    internal static bool IsEventConstruct(Type type)
    {
        if (typeof(IEvent).IsAssignableFrom(type))
        {
            return true;
        }

        // A declaration source may describe events alongside commands and queries, so it counts for every axis
        // rather than only for the messages one scan can see. The registry applies each declaration to the message
        // it names, whatever axis registered the source.
        if (typeof(IMultiMessageDefinition).IsAssignableFrom(type))
        {
            return true;
        }

        return type.GetInterfaces().Any(static contract =>
        {
            if (!contract.IsGenericType)
            {
                return HandlerContracts.Contains(contract);
            }

            var contractDefinition = contract.GetGenericTypeDefinition();

            // A message definition declares metadata for an event rather than implementing a handler contract.
            // Both shapes count: the keyed one that types a single declaration, and the describe one that declares
            // several without an explicit interface implementation per value.
            if (contractDefinition == typeof(IMessageDefinition<,>) ||
                contractDefinition == typeof(IMessageDefinition<>))
            {
                return typeof(IEvent).IsAssignableFrom(contract.GetGenericArguments()[0]);
            }

            if (HandlerContracts.Contains(contractDefinition))
            {
                return true;
            }

            // A pipeline handler written against the messaging-level contract counts when its message type is
            // constrained to this axis. Without this, a cross-cutting guard has to be written once per axis, and the
            // code being copied is usually the code least safe to have two copies of.
            return MessagingHandlerContracts.NamesMessageAssignableTo(contract, typeof(IEvent));
        });
    }
}
