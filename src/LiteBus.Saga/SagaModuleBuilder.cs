using System.Collections.Generic;
using System.Linq;
using LiteBus.Commands.Abstractions;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Orchestration;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Saga.Correlation;
using Microsoft.Extensions.Logging;

namespace LiteBus.Saga;

/// <summary>
///     Registers saga state types, message correlations, step orchestrators, and the saga store for one saga composition.
/// </summary>
/// <example>
///     <code>
///         <![CDATA[
///         builder
///             .DefineState<OrderSagaState>("order-saga")
///             .StartsWith<OrderPlaced>("order-saga", message => message.OrderId.ToString())
///             .ContinuesWith<PaymentReceived>("order-saga", message => message.OrderId.ToString())
///             .UseInMemoryStorage();
///         ]]>
///     </code>
/// </example>
public sealed class SagaModuleBuilder
{
    private readonly SagaStateTypeRegistry _registry = new();

    private readonly SagaCorrelationRegistry _correlations = new();

    private ISagaStorageModule? _storageModule;

    private readonly List<SagaOrchestratorRegistration> _orchestrators = [];

    /// <summary>
    ///     <see langword="true" /> when a saga store was selected explicitly.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> when one storage module was registered.
    /// </value>
    public bool IsStorageConfigured => _storageModule is not null;

    /// <summary>
    ///     Registers a saga state type for one stable saga definition identifier.
    /// </summary>
    /// <typeparam name="TState">The saga state type.</typeparam>
    /// <param name="sagaDefinitionId">The saga definition identifier stored in durable saga rows.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentException">
    ///     <paramref name="sagaDefinitionId" /> is <see langword="null" />, empty, or whitespace.
    /// </exception>
    /// <exception cref="DurableStorageConfigurationException">
    ///     A different state type is already registered for <paramref name="sagaDefinitionId" />.
    /// </exception>
    public SagaModuleBuilder RegisterState<TState>(string sagaDefinitionId)
        where TState : class, new()
    {
        return DefineState<TState>(sagaDefinitionId);
    }

    /// <summary>
    ///     Registers a saga state type for one stable saga definition identifier.
    /// </summary>
    /// <typeparam name="TState">The saga state type.</typeparam>
    /// <param name="sagaDefinitionId">The saga definition identifier stored in durable saga rows.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentException">
    ///     <paramref name="sagaDefinitionId" /> is <see langword="null" />, empty, or whitespace.
    /// </exception>
    /// <exception cref="DurableStorageConfigurationException">
    ///     A different state type is already registered for <paramref name="sagaDefinitionId" />.
    /// </exception>
    public SagaModuleBuilder DefineState<TState>(string sagaDefinitionId)
        where TState : class, new()
    {
        _registry.RegisterStateType<TState>(sagaDefinitionId);
        return this;
    }

    /// <summary>
    ///     Maps one message contract name to a saga definition identifier registered through
    ///     <see cref="DefineState{TState}" />.
    /// </summary>
    /// <param name="contractName">The durable message contract name.</param>
    /// <param name="sagaDefinitionId">The saga definition identifier that owns state for the contract.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentException">
    ///     <paramref name="contractName" /> or <paramref name="sagaDefinitionId" /> is <see langword="null" />,
    ///     empty, or whitespace.
    /// </exception>
    /// <exception cref="DurableStorageConfigurationException">
    ///     A different saga definition is already mapped for <paramref name="contractName" />.
    /// </exception>
    /// <remarks>
    ///     Module build fails when <paramref name="sagaDefinitionId" /> has no registered state type, so a misspelled
    ///     definition identifier cannot leave the saga silently inactive.
    /// </remarks>
    public SagaModuleBuilder MapContract(string contractName, string sagaDefinitionId)
    {
        _registry.MapContract(contractName, sagaDefinitionId);
        return this;
    }

    /// <summary>
    ///     Registers one saga state type and uses the same identifier for both definition and contract mapping.
    /// </summary>
    /// <typeparam name="TState">The saga state type.</typeparam>
    /// <param name="contractName">The contract name used as the saga definition identifier.</param>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     Equivalent to <c>DefineState&lt;TState&gt;(contractName)</c> for single-contract workflows.
    /// </remarks>
    /// <exception cref="ArgumentException">
    ///     <paramref name="contractName" /> is <see langword="null" />, empty, or whitespace.
    /// </exception>
    /// <exception cref="DurableStorageConfigurationException">
    ///     A different state type is already registered for <paramref name="contractName" />.
    /// </exception>
    public SagaModuleBuilder MapState<TState>(string contractName)
        where TState : class, new()
    {
        _registry.RegisterStateType<TState>(contractName);
        return this;
    }

    /// <summary>
    ///     Registers a message type whose business key may create the saga instance.
    /// </summary>
    /// <typeparam name="TMessage">The message type that starts the saga.</typeparam>
    /// <param name="sagaDefinitionId">The saga definition identifier that owns the instance.</param>
    /// <param name="correlationKey">The selector that extracts the business key from a message.</param>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     A starting message creates the instance under its business key when no row exists yet and continues the
    ///     instance when one does, so two envelopes with different trace correlation identifiers converge on one
    ///     saga row. The envelope correlation stays the fallback only for a contract with no business-key
    ///     registration.
    /// </remarks>
    /// <exception cref="ArgumentException">
    ///     <paramref name="sagaDefinitionId" /> is <see langword="null" />, empty, or whitespace.
    /// </exception>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="correlationKey" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="DurableStorageConfigurationException">
    ///     A conflicting business-key registration already exists for <typeparamref name="TMessage" />.
    /// </exception>
    public SagaModuleBuilder StartsWith<TMessage>(string sagaDefinitionId, Func<TMessage, string> correlationKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sagaDefinitionId);
        ArgumentNullException.ThrowIfNull(correlationKey);

        _correlations.RegisterStarter(
            typeof(TMessage),
            sagaDefinitionId,
            message => correlationKey((TMessage) message),
            correlationKey);
        return this;
    }

    /// <summary>
    ///     Registers a message type whose business key applies only to an existing saga instance.
    /// </summary>
    /// <typeparam name="TMessage">The message type that continues the saga.</typeparam>
    /// <param name="sagaDefinitionId">The saga definition identifier that owns the instance.</param>
    /// <param name="correlationKey">The selector that extracts the business key from a message.</param>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     A continuing message with no saga instance is skipped and logged at debug level instead of creating one.
    ///     The envelope correlation stays the fallback only for a contract with no business-key registration.
    /// </remarks>
    /// <exception cref="ArgumentException">
    ///     <paramref name="sagaDefinitionId" /> is <see langword="null" />, empty, or whitespace.
    /// </exception>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="correlationKey" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="DurableStorageConfigurationException">
    ///     A conflicting business-key registration already exists for <typeparamref name="TMessage" />.
    /// </exception>
    public SagaModuleBuilder ContinuesWith<TMessage>(string sagaDefinitionId, Func<TMessage, string> correlationKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sagaDefinitionId);
        ArgumentNullException.ThrowIfNull(correlationKey);

        _correlations.RegisterContinuer(
            typeof(TMessage),
            sagaDefinitionId,
            message => correlationKey((TMessage) message),
            correlationKey);
        return this;
    }

    /// <summary>
    ///     Registers one step orchestrator that starts or resumes on its trigger message and on orchestrator wakeups.
    /// </summary>
    /// <typeparam name="TOrchestrator">The orchestrator type that defines the workflow.</typeparam>
    /// <typeparam name="TState">The orchestrator state type.</typeparam>
    /// <typeparam name="TTrigger">The message type that starts or resumes the orchestrated workflow.</typeparam>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     The orchestrator state is persisted as <see cref="SagaOrchestration{TState}" /> under the orchestrator saga
    ///     definition identifier, so the trigger registers a business-key starter for <typeparamref name="TTrigger" />
    ///     that converges on one row per business key. An identical repeat for the same orchestrator type and saga
    ///     definition identifier is a no-op; a different orchestrator type for an owned definition fails composition
    ///     and names both sources.
    /// </remarks>
    /// <exception cref="ArgumentException">The orchestrator saga definition identifier is blank.</exception>
    /// <exception cref="DurableStorageConfigurationException">
    ///     Another orchestrator already owns the saga definition, the orchestrator defines no steps, or its step
    ///     ordering repeats a key, names a missing step, or forms a cycle.
    /// </exception>
    public SagaModuleBuilder AddOrchestrator<TOrchestrator, TState, TTrigger>()
        where TOrchestrator : class, ISagaOrchestrator<TState, TTrigger>, new()
        where TState : class
        where TTrigger : notnull
    {
        var orchestrator = new TOrchestrator();

        ArgumentException.ThrowIfNullOrWhiteSpace(orchestrator.SagaDefinitionId);

        var sagaDefinitionId = orchestrator.SagaDefinitionId;
        var existing = _orchestrators.FirstOrDefault(registration =>
            string.Equals(registration.SagaDefinitionId, sagaDefinitionId, StringComparison.Ordinal));

        if (existing is not null)
        {
            if (existing.OrchestratorType == typeof(TOrchestrator))
            {
                return this;
            }

            throw new DurableStorageConfigurationException(
                $"Conflicting saga orchestrators for saga definition '{sagaDefinitionId}': " +
                $"existing '{existing.OrchestratorType.FullName}' conflicts with requested '{typeof(TOrchestrator).FullName}'.");
        }

        if (orchestrator.Steps is null || orchestrator.Steps.Count == 0)
        {
            throw new DurableStorageConfigurationException(
                $"Saga orchestrator '{typeof(TOrchestrator).FullName}' for saga definition '{sagaDefinitionId}' defines no steps.");
        }

        SagaOrchestratorSteps.OrderSteps(sagaDefinitionId, orchestrator.Steps);

        _registry.RegisterStateType<SagaOrchestration<TState>>(sagaDefinitionId);

        Func<TTrigger, string> correlationKey = orchestrator.CorrelationKey;

        _correlations.RegisterStarter(
            typeof(TTrigger),
            sagaDefinitionId,
            message => correlationKey((TTrigger) message),
            correlationKey);

        _orchestrators.Add(new SagaOrchestratorRegistration(
            sagaDefinitionId,
            typeof(TOrchestrator),
            orchestrator,
            typeof(TState),
            typeof(TTrigger),
            typeof(SagaOrchestratorRunner<TState, TTrigger>),
            services => CreateRunner<TOrchestrator, TState, TTrigger>(orchestrator, services, sagaDefinitionId)));

        return this;
    }

    /// <summary>
    ///     Selects the in-memory saga store for tests and local hosts.
    /// </summary>
    /// <returns>The current builder.</returns>
    /// <exception cref="DurableStorageConfigurationException">Storage was already selected.</exception>
    public SagaModuleBuilder UseInMemoryStorage()
    {
        return RegisterStorage(new InMemorySagaStorageModule());
    }

    /// <summary>
    ///     Registers the single storage module owned by this saga composition.
    /// </summary>
    /// <param name="storageModule">The saga storage module.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="storageModule" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="DurableStorageConfigurationException">Storage was already selected.</exception>
    public SagaModuleBuilder RegisterStorage(ISagaStorageModule storageModule)
    {
        ArgumentNullException.ThrowIfNull(storageModule);

        if (_storageModule is not null)
        {
            throw new DurableStorageConfigurationException(
                "Saga storage is already configured. Select exactly one saga storage implementation.");
        }

        _storageModule = storageModule;
        return this;
    }

    /// <summary>
    ///     Throws when a mapped contract or a business-key registration names a saga definition with no registered
    ///     state type.
    /// </summary>
    /// <exception cref="DurableStorageConfigurationException">
    ///     A contract mapping or a business-key registration names a saga definition identifier with no registered
    ///     state type.
    /// </exception>
    internal void ValidateContractMappings()
    {
        _registry.ValidateContractMappings();
        ValidateCorrelationRegistrations();
    }

    /// <summary>
    ///     <see langword="true" /> when a message business-key registration exists.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> when a starter or continuer was registered.
    /// </value>
    internal bool HasCorrelationRegistrations => _correlations.HasRegistrations;

    /// <summary>
    ///     <see langword="true" /> when a step orchestrator was registered.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> when <c>AddOrchestrator</c> ran at least once.
    /// </value>
    internal bool HasOrchestrators => _orchestrators.Count > 0;

    /// <summary>
    ///     Collects the configured saga state type registry.
    /// </summary>
    /// <returns>The registry built from configuration callbacks.</returns>
    internal ISagaStateTypeRegistry CollectStateTypeRegistry()
    {
        return _registry;
    }

    /// <summary>
    ///     Collects the configured message business-key resolver.
    /// </summary>
    /// <returns>The resolver built from starter and continuer registrations.</returns>
    internal ISagaCorrelationResolver CollectCorrelationResolver()
    {
        return _correlations;
    }

    /// <summary>
    ///     Collects the orchestrator registrations in the order their <c>AddOrchestrator</c> calls ran.
    /// </summary>
    /// <returns>The orchestrator registrations for dependency registration.</returns>
    internal IReadOnlyList<SagaOrchestratorRegistration> CollectOrchestratorRegistrations()
    {
        return _orchestrators;
    }

    private static SagaOrchestratorRunner<TState, TTrigger> CreateRunner<TOrchestrator, TState, TTrigger>(
        TOrchestrator orchestrator,
        IServiceProvider services,
        string sagaDefinitionId)
        where TOrchestrator : class, ISagaOrchestrator<TState, TTrigger>
        where TState : class
        where TTrigger : notnull
    {
        var store = (ISagaStore?) services.GetService(typeof(ISagaStore))
            ?? throw new LiteBusConfigurationException(
                $"Saga orchestrator for saga definition '{sagaDefinitionId}' requires an {nameof(ISagaStore)} registration. Select one saga storage module inside EnableSaga.");
        var scheduler = (ISagaScheduler?) services.GetService(typeof(ISagaScheduler))
            ?? throw new LiteBusConfigurationException(
                $"Saga orchestrator for saga definition '{sagaDefinitionId}' requires an {nameof(ISagaScheduler)} registration. Enable the saga outbox integration so wakeups can be scheduled.");
        var commands = (ICommandMediator?) services.GetService(typeof(ICommandMediator))
            ?? throw new LiteBusConfigurationException(
                $"Saga orchestrator for saga definition '{sagaDefinitionId}' requires an {nameof(ICommandMediator)} registration. Compose the command module so participant commands can be sent.");
        var clock = (TimeProvider?) services.GetService(typeof(TimeProvider));
        var logger = (ILogger<SagaOrchestratorRunner<TState, TTrigger>>?) services.GetService(
            typeof(ILogger<SagaOrchestratorRunner<TState, TTrigger>>));

        return new SagaOrchestratorRunner<TState, TTrigger>(orchestrator, store, scheduler, commands, clock, logger);
    }

    private void ValidateCorrelationRegistrations()
    {
        var missing = _correlations.CollectRegistrations()
            .Where(registration => _registry.ResolveStateType(registration.SagaDefinitionId) is null)
            .OrderBy(registration => registration.MessageType.FullName, StringComparer.Ordinal)
            .Select(registration =>
                $"Saga message '{registration.MessageType.FullName}' is correlated to saga definition " +
                $"'{registration.SagaDefinitionId}', which has no registered state type.")
            .ToArray();

        if (missing.Length > 0)
        {
            throw new DurableStorageConfigurationException(string.Join(" ", missing));
        }
    }

    /// <summary>
    ///     Collects the explicitly selected saga storage module.
    /// </summary>
    /// <returns>The selected storage module.</returns>
    /// <exception cref="DurableStorageConfigurationException">No saga storage was selected.</exception>
    internal ISagaStorageModule CollectStorageModule()
    {
        return _storageModule ?? throw new DurableStorageConfigurationException(
            "Saga storage is required. Call UseInMemoryStorage or a storage adapter method such as UsePostgreSqlStorage inside EnableSaga(...).");
    }
}
