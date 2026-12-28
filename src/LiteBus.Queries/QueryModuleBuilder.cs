using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using LiteBus.Messaging.Abstractions;
using LiteBus.Queries.Abstractions;
using LiteBus.Queries.UnitOfWork;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Queries;

/// <summary>
///     Registers query types and contracts for the query axis.
/// </summary>
/// <example>
///     Register the order query handler:
///     <code><![CDATA[
///         queries.Register<GetOrderQueryHandler>();
///     ]]></code>
/// </example>
public sealed class QueryModuleBuilder
{
    private static readonly HashSet<Type> HandlerContracts =
    [
        typeof(IQueryHandler<,>),
        typeof(IQueryPreHandler),
        typeof(IQueryPreHandler<>),
        typeof(IQueryGuard<>),
        typeof(IQueryValidator<>),
        typeof(IQueryShortcut<,>),
        typeof(IQueryRefusalMapper<,>),
        typeof(IStreamQueryShortcut<,>),
        typeof(IStreamQueryRefusalMapper<,>),
        typeof(IQueryPostHandler),
        typeof(IQueryPostHandler<>),
        typeof(IQueryPostHandler<,>),
        typeof(IQueryErrorHandler),
        typeof(IQueryErrorHandler<>),
        typeof(IQueryErrorHandler<,>),
        typeof(IStreamQueryHandler<,>),
        typeof(IStreamQueryPostHandler<,>),
        typeof(IQueryCompletionHandler),
        typeof(IQueryCompletionHandler<>),
        typeof(IQueryCompletionHandler<,>)
    ];

    private readonly IMessageRegistry _messageRegistry;

    /// <summary>
    ///     Registers query types immediately on the shared message registry.
    /// </summary>
    /// <param name="messageRegistry">Receives each query registration immediately.</param>
    /// <param name="contracts">Collects persisted query contract registrations.</param>
    /// <exception cref="ArgumentNullException"><paramref name="contracts" /> is <see langword="null" />.</exception>
    public QueryModuleBuilder(IMessageRegistry messageRegistry, IContractWriter contracts)
    {
        _messageRegistry = messageRegistry;
        ArgumentNullException.ThrowIfNull(contracts);
        Contracts = contracts;
    }

    /// <summary>
    ///     Contract writer for persisted query contracts.
    /// </summary>
    public IContractWriter Contracts { get; }

    /// <summary>
    ///     Gets the unit of work implementation type registered through <c>UseUnitOfWork</c>, or <see langword="null" />
    ///     when the application commits its own way.
    /// </summary>
    /// <remarks>
    ///     The module reads this after the configuration action runs, so it can register the implementation as the
    ///     scoped <see cref="IUnitOfWork" />.
    /// </remarks>
    internal Type? UnitOfWorkType { get; private set; }

    /// <summary>
    ///     Registers the application's unit of work, committed once per successful query mediation.
    /// </summary>
    /// <typeparam name="TUnitOfWork">The unit of work implementation, constructed by the container once per mediation scope.</typeparam>
    /// <returns>This builder.</returns>
    /// <exception cref="LiteBusConfigurationException"><c>UseUnitOfWork</c> was already called on this builder.</exception>
    /// <remarks>
    ///     <para>
    ///         Registers <typeparamref name="TUnitOfWork" /> as the scoped <see cref="IUnitOfWork" /> and a completion
    ///         handler at <see cref="HandlerPriorities.UnitOfWork" /> that calls <c>CommitAsync</c> only when the
    ///         mediation ended with <see cref="MediationOutcome.Succeeded" />. A denial, a validation failure, a
    ///         shortcut answer, a fault, and a cancellation all end without committing.
    ///     </para>
    ///     <para>
    ///         A commit that throws fails the mediation with that exception: the completion stage suppresses a handler
    ///         fault only when the mediation had already failed, so after a success the fault propagates to the caller
    ///         of <c>QueryAsync</c>.
    ///     </para>
    ///     <para>
    ///         When <typeparamref name="TUnitOfWork" /> implements <see cref="IUnitOfWorkBoundary" />, a pre-handler
    ///         running before every other pre-handler calls <c>BeginAsync</c> once per mediation, after guards,
    ///         validators and shortcuts have let the query through, and the completion handler calls
    ///         <c>RollbackAsync</c> when the mediation does not succeed after the transaction was opened. A unit of
    ///         work that does not implement the interface behaves exactly as before: nothing is opened and nothing is
    ///         rolled back.
    ///     </para>
    ///     <para>
    ///         LiteBus never opens or owns the transaction; the implementation does. Calling this twice on one builder
    ///         is a configuration error, because two commits would order by registration sequence with no way to say
    ///         which one the transaction belongs to. Registering it on the command module with a different type is
    ///         allowed, and each axis then commits its own, but prefer one type: the shared <see cref="IUnitOfWork" />
    ///         service resolves to the first module's registration.
    ///     </para>
    /// </remarks>
    public QueryModuleBuilder UseUnitOfWork<TUnitOfWork>()
        where TUnitOfWork : class, IUnitOfWork
    {
        if (UnitOfWorkType is not null)
        {
            throw new LiteBusConfigurationException(
                $"A unit of work is already registered on this query module builder: '{UnitOfWorkType.Name}'. " +
                "Call UseUnitOfWork once per axis; registering it on the command module with a different type is allowed.");
        }

        UnitOfWorkType = typeof(TUnitOfWork);

        Register<QueryUnitOfWorkCompletionHandler<TUnitOfWork>>();

        if (typeof(IUnitOfWorkBoundary).IsAssignableFrom(typeof(TUnitOfWork)))
        {
            Register<QueryUnitOfWorkBoundaryPreHandler<TUnitOfWork>>();
        }

        return this;
    }

    /// <summary>
    ///     Registers the built-in unit of work whose commit performs no storage operation.
    /// </summary>
    /// <returns>This builder.</returns>
    /// <exception cref="LiteBusConfigurationException">A unit of work was already registered on this builder.</exception>
    /// <remarks>
    ///     Use this when a query pipeline requires an <see cref="IUnitOfWork" /> registration but the query handlers
    ///     only read or commit through another axis. The normal query completion stage still runs and calls
    ///     <see cref="NoOpUnitOfWork.CommitAsync" />, which completes without changing state.
    /// </remarks>
    public QueryModuleBuilder UseNoOpUnitOfWork()
    {
        return UseUnitOfWork<NoOpUnitOfWork>();
    }

    /// <summary>
    ///     Registers a query type for the message registry.
    /// </summary>
    /// <typeparam name="T">The query or query handler type to register.</typeparam>
    /// <returns>This builder.</returns>
    /// <exception cref="LiteBusNotSupportedException"><typeparamref name="T" /> is not a query construct.</exception>
    public QueryModuleBuilder Register<T>()
    {
        return Register(typeof(T));
    }

    /// <summary>
    ///     Registers a query type for the message registry.
    /// </summary>
    /// <param name="type">The query or query handler type to register.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="type" /> is <see langword="null" />.</exception>
    /// <exception cref="LiteBusNotSupportedException">The type is not a query construct.</exception>
    public QueryModuleBuilder Register(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (!IsQueryConstruct(type))
        {
            throw new LiteBusNotSupportedException($"The given type '{type.Name}' is not a query construct and cannot be registered.");
        }

        _messageRegistry.Register(type);
        return this;
    }

    /// <summary>
    ///     Registers all concrete query and query handler types from the specified assembly.
    /// </summary>
    /// <param name="assembly">The assembly from which to register query types.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="assembly" /> is <see langword="null" />.</exception>
    public QueryModuleBuilder RegisterFromAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        foreach (var registrableQueryConstruct in AssemblyTypeScanner.GetLoadableTypes(assembly)
                     .Where(static type => type is { IsClass: true, IsAbstract: false } && IsQueryConstruct(type)))
        {
            _messageRegistry.RegisterFromScan(registrableQueryConstruct);
        }

        return this;
    }

    /// <summary>
    ///     Determines whether a type is a query message or implements a query handler contract.
    /// </summary>
    /// <param name="type">The candidate type.</param>
    /// <returns><see langword="true" /> when the type belongs to the query axis; otherwise, <see langword="false" />.</returns>
    internal static bool IsQueryConstruct(Type type)
    {
        if (typeof(IQuery).IsAssignableFrom(type))
        {
            return true;
        }

        // A declaration source may describe queries alongside commands and events, so it counts for every axis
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

            // A message definition declares metadata for a query rather than implementing a handler contract.
            // Both shapes count: the keyed one that types a single declaration, and the describe one that declares
            // several without an explicit interface implementation per value.
            if (contractDefinition == typeof(IMessageDefinition<,>) ||
                contractDefinition == typeof(IMessageDefinition<>))
            {
                return typeof(IQuery).IsAssignableFrom(contract.GetGenericArguments()[0]);
            }

            if (HandlerContracts.Contains(contractDefinition))
            {
                return true;
            }

            // A pipeline handler written against the messaging-level contract counts when its message type is
            // constrained to this axis. Without this, a cross-cutting guard has to be written once per axis, and the
            // code being copied is usually the code least safe to have two copies of.
            return MessagingHandlerContracts.NamesMessageAssignableTo(contract, typeof(IQuery));
        });
    }
}
