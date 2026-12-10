using LiteBus.Inbox.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Correlation;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.UnitTests.Saga;

/// <summary>
///     Verifies saga business-key correlation resolves instances from message bodies.
/// </summary>
public sealed class SagaBusinessKeyCorrelationTests
{
    /// <summary>
    ///     Verifies a starting message creates one instance under its business key across envelopes with different
    ///     trace correlation identifiers.
    /// </summary>
    [Fact]
    public async Task BeforeDispatchAsync_WhenStarterCarriesBusinessKey_CreatesOneInstanceForDifferentTraceIds()
    {
        var serializer = new SystemTextJsonMessageSerializer();
        var contracts = new MessageContractRegistry();
        contracts.Register<StartOrderCommand>("start-order");
        var hook = CreateHook(serializer, contracts, builder =>
        {
            builder.DefineState<BusinessKeySagaState>("order-saga");
            builder.StartsWith<StartOrderCommand>("order-saga", message => message.OrderId);
        });
        var context = hook.Context;
        var store = hook.Store;

        var firstPayload = await serializer.SerializeAsync(new StartOrderCommand { OrderId = "order-7" }).ConfigureAwait(false);
        var first = new BusinessKeyEnvelope("start-order", "trace-1", firstPayload);

        await hook.Hook.BeforeDispatchAsync(first).ConfigureAwait(false);
        hook.Hook.PrepareDispatchScope(first);
        context.Correlation.Should().Be(new SagaCorrelation
        {
            CorrelationId = "order-7",
            SagaDefinitionId = "order-saga"
        });
        context.SetState(new BusinessKeySagaState { Step = 1 });
        await hook.Hook.AfterDispatchAsync(first).ConfigureAwait(false);

        var secondPayload = await serializer.SerializeAsync(new StartOrderCommand { OrderId = "order-7" }).ConfigureAwait(false);
        var second = new BusinessKeyEnvelope("start-order", "trace-2", secondPayload);

        await hook.Hook.BeforeDispatchAsync(second).ConfigureAwait(false);
        hook.Hook.PrepareDispatchScope(second);
        context.Correlation.Should().Be(new SagaCorrelation
        {
            CorrelationId = "order-7",
            SagaDefinitionId = "order-saga"
        });
        context.SetState(new BusinessKeySagaState { Step = 2 });
        await hook.Hook.AfterDispatchAsync(second).ConfigureAwait(false);

        var instance = await store.LoadAsync<BusinessKeySagaState>(new SagaCorrelation
        {
            CorrelationId = "order-7",
            SagaDefinitionId = "order-saga"
        }).ConfigureAwait(false);

        instance.Should().NotBeNull();
        instance!.State.Step.Should().Be(2);
        instance.Version.Should().Be(2);

        var traceRow = await store.LoadAsync<BusinessKeySagaState>(new SagaCorrelation
        {
            CorrelationId = "trace-1",
            SagaDefinitionId = "order-saga"
        }).ConfigureAwait(false);

        traceRow.Should().BeNull();
    }

    /// <summary>
    ///     Verifies a continuing message with no saga instance is skipped without invoking the dispatcher.
    /// </summary>
    [Fact]
    public async Task BeforeDispatchAsync_WhenContinuerHasNoInstance_SkipsDispatch()
    {
        var serializer = new SystemTextJsonMessageSerializer();
        var contracts = new MessageContractRegistry();
        contracts.Register<ContinueOrderCommand>("continue-order");
        var hook = CreateHook(serializer, contracts, builder =>
        {
            builder.DefineState<BusinessKeySagaState>("order-saga");
            builder.ContinuesWith<ContinueOrderCommand>("order-saga", message => message.OrderId);
        });

        var payload = await serializer.SerializeAsync(new ContinueOrderCommand { OrderId = "order-9" }).ConfigureAwait(false);
        var envelope = new BusinessKeyEnvelope("continue-order", "trace-9", payload);

        await hook.Hook.BeforeDispatchAsync(envelope).ConfigureAwait(false);
        hook.Hook.PrepareDispatchScope(envelope);

        hook.Context.IsActive.Should().BeFalse();
        hook.Hook.ShouldDispatch(envelope).Should().BeFalse();

        var instance = await hook.Store.LoadAsync<BusinessKeySagaState>(new SagaCorrelation
        {
            CorrelationId = "order-9",
            SagaDefinitionId = "order-saga"
        }).ConfigureAwait(false);

        instance.Should().BeNull();
    }

    /// <summary>
    ///     Verifies a continuing message attaches to an existing instance under the same business key.
    /// </summary>
    [Fact]
    public async Task BeforeDispatchAsync_WhenContinuerHasInstance_AttachesLoadedState()
    {
        var serializer = new SystemTextJsonMessageSerializer();
        var contracts = new MessageContractRegistry();
        contracts.Register<ContinueOrderCommand>("continue-order");
        var hook = CreateHook(serializer, contracts, builder =>
        {
            builder.DefineState<BusinessKeySagaState>("order-saga");
            builder.ContinuesWith<ContinueOrderCommand>("order-saga", message => message.OrderId);
        });
        var correlation = new SagaCorrelation
        {
            CorrelationId = "order-9",
            SagaDefinitionId = "order-saga"
        };

        await hook.Store.SaveAsync(SagaSaveItem<BusinessKeySagaState>.From(
            correlation,
            new BusinessKeySagaState { Step = 3 },
            0)).ConfigureAwait(false);

        var payload = await serializer.SerializeAsync(new ContinueOrderCommand { OrderId = "order-9" }).ConfigureAwait(false);
        var envelope = new BusinessKeyEnvelope("continue-order", "trace-9", payload);

        await hook.Hook.BeforeDispatchAsync(envelope).ConfigureAwait(false);
        hook.Hook.PrepareDispatchScope(envelope);

        hook.Context.IsActive.Should().BeTrue();
        hook.Context.Correlation.Should().Be(correlation);
        hook.Context.GetState<BusinessKeySagaState>().Step.Should().Be(3);

        hook.Hook.AbandonDispatchScope(envelope);
    }

    /// <summary>
    ///     Verifies a contract with no business-key registration keeps the envelope correlation behavior.
    /// </summary>
    [Fact]
    public async Task BeforeDispatchAsync_WhenContractHasNoRegistration_UsesEnvelopeCorrelation()
    {
        var serializer = new SystemTextJsonMessageSerializer();
        var contracts = new MessageContractRegistry();
        contracts.Register<LegacyCommand>("legacy");
        var hook = CreateHook(serializer, contracts, builder =>
        {
            builder.DefineState<BusinessKeySagaState>("order-saga");
            builder.MapContract("legacy", "order-saga");
        });

        var payload = await serializer.SerializeAsync(new LegacyCommand { OrderId = "order-7" }).ConfigureAwait(false);
        var envelope = new BusinessKeyEnvelope("legacy", "trace-3", payload);

        await hook.Hook.BeforeDispatchAsync(envelope).ConfigureAwait(false);
        hook.Hook.PrepareDispatchScope(envelope);

        hook.Context.IsActive.Should().BeTrue();
        hook.Context.Correlation.Should().Be(new SagaCorrelation
        {
            CorrelationId = "trace-3",
            SagaDefinitionId = "order-saga"
        });
        hook.Context.SetState(new BusinessKeySagaState { Step = 1 });
        await hook.Hook.AfterDispatchAsync(envelope).ConfigureAwait(false);

        var instance = await hook.Store.LoadAsync<BusinessKeySagaState>(new SagaCorrelation
        {
            CorrelationId = "trace-3",
            SagaDefinitionId = "order-saga"
        }).ConfigureAwait(false);

        instance.Should().NotBeNull();

        hook.Hook.AbandonDispatchScope(envelope);
    }

    /// <summary>
    ///     Verifies a starting message with a blank business key suppresses the dispatch without falling back
    ///     to the envelope correlation, so the handler never runs without a saga scope.
    /// </summary>
    [Fact]
    public async Task BeforeDispatchAsync_WhenStarterKeyIsBlank_SuppressesDispatch()
    {
        var serializer = new SystemTextJsonMessageSerializer();
        var contracts = new MessageContractRegistry();
        contracts.Register<StartOrderCommand>("start-order");
        var hook = CreateHook(serializer, contracts, builder =>
        {
            builder.DefineState<BusinessKeySagaState>("order-saga");
            builder.StartsWith<StartOrderCommand>("order-saga", message => message.OrderId);
        });

        var payload = await serializer.SerializeAsync(new StartOrderCommand { OrderId = string.Empty }).ConfigureAwait(false);
        var envelope = new BusinessKeyEnvelope("start-order", "trace-blank", payload);

        await hook.Hook.BeforeDispatchAsync(envelope).ConfigureAwait(false);
        hook.Hook.PrepareDispatchScope(envelope);

        hook.Context.IsActive.Should().BeFalse();
        hook.Hook.ShouldDispatch(envelope).Should().BeFalse();

        var instance = await hook.Store.LoadAsync<BusinessKeySagaState>(new SagaCorrelation
        {
            CorrelationId = "trace-blank",
            SagaDefinitionId = "order-saga"
        }).ConfigureAwait(false);

        instance.Should().BeNull();
    }

    /// <summary>
    ///     Verifies one business key isolates saga instances across tenants.
    /// </summary>
    [Fact]
    public async Task BeforeDispatchAsync_WhenTenantsShareBusinessKey_IsolatesInstancesByTenant()
    {
        var serializer = new SystemTextJsonMessageSerializer();
        var contracts = new MessageContractRegistry();
        contracts.Register<StartOrderCommand>("start-order");
        var hook = CreateHook(serializer, contracts, builder =>
        {
            builder.DefineState<BusinessKeySagaState>("order-saga");
            builder.StartsWith<StartOrderCommand>("order-saga", message => message.OrderId);
        });

        var payload = await serializer.SerializeAsync(new StartOrderCommand { OrderId = "order-7" }).ConfigureAwait(false);

        foreach (var tenant in new[] { "tenant-a", "tenant-b" })
        {
            var envelope = new BusinessKeyEnvelope("start-order", $"trace-{tenant}", payload, tenant);
            await hook.Hook.BeforeDispatchAsync(envelope).ConfigureAwait(false);
            hook.Hook.PrepareDispatchScope(envelope);
            hook.Context.SetState(new BusinessKeySagaState { Step = 1 });
            await hook.Hook.AfterDispatchAsync(envelope).ConfigureAwait(false);
        }

        foreach (var tenant in new[] { "tenant-a", "tenant-b" })
        {
            var instance = await hook.Store.LoadAsync<BusinessKeySagaState>(new SagaCorrelation
            {
                CorrelationId = "order-7",
                SagaDefinitionId = "order-saga",
                TenantId = tenant
            }).ConfigureAwait(false);

            instance.Should().NotBeNull();
            instance!.State.Step.Should().Be(1);
        }
    }

    /// <summary>
    ///     Verifies two inbox envelopes with different trace identifiers converge on one saga row through the real
    ///     envelope adapter payload.
    /// </summary>
    [Fact]
    public async Task ProcessPendingAsync_WhenTracesDifferButBusinessKeyMatches_ConvergesOnOneRow()
    {
        var store = new InMemoryInboxStore();
        var serializer = new SystemTextJsonMessageSerializer();
        var sagaStore = new InMemorySagaStore(serializer);
        var contracts = new MessageContractRegistry();
        contracts.Register<StartOrderCommand>("start-order");

        var builder = new SagaModuleBuilder();
        builder.DefineState<BusinessKeySagaState>("order-saga");
        builder.StartsWith<StartOrderCommand>("order-saga", message => message.OrderId);
        builder.ValidateContractMappings();
        var registry = builder.CollectStateTypeRegistry();

        var context = new SagaExecutionContext();
        var hook = new SagaProcessorHook(
            sagaStore,
            registry,
            builder.CollectCorrelationResolver(),
            serializer,
            context,
            contracts);
        var services = new ServiceCollection();
        services.AddSingleton<IInboxStore>(store);
        services.AddSingleton<IInboxProcessingStore>(store);
        services.AddSingleton<IInboxLeaseStore>(store);
        services.AddSingleton<IInboxStateWriter>(store);
        services.AddSingleton<ISagaStore>(sagaStore);
        services.AddSingleton<ISagaStateTypeRegistry>(registry);
        services.AddSingleton(context);
        services.AddSingleton<ISagaContext>(context);
        services.AddSingleton<IProcessorEnvelopeHook>(hook);
        services.AddSingleton<IContractReader>(contracts);
        services.AddSingleton<IMessageSerializer>(serializer);
        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.AddSingleton<IInboxDispatcher, BusinessKeyMutatingDispatcher>();
        var options = new InboxProcessorOptions { BatchSize = 10, DispatcherConcurrency = 1 };
        services.AddSingleton(options);
        services.AddSingleton<IInboxProcessor>(sp => new PipelinedInboxProcessor(
            sp.GetRequiredService<IInboxLeaseStore>(),
            sp.GetRequiredService<IInboxStateWriter>(),
            sp.GetRequiredService<IInboxDispatcher>(),
            options,
            sp.GetRequiredService<TimeProvider>(),
            sp.GetServices<IProcessorEnvelopeHook>().ToArray()));

        var provider = services.BuildServiceProvider();
        await using var providerDisposal = provider.ConfigureAwait(false);
        var inbox = new Inbox.Inbox(
            store,
            new InboxEnvelopeFactory(
                provider.GetRequiredService<IContractReader>(),
                provider.GetRequiredService<IMessageSerializer>(),
                TimeProvider.System));

        await inbox.AcceptAsync(InboxAcceptItem<StartOrderCommand>.From(
            new StartOrderCommand { OrderId = "order-7" },
            InboxAcceptMetadata.Immediate with { Trace = new MessageTrace.Correlated("trace-1") })).ConfigureAwait(false);
        await inbox.AcceptAsync(InboxAcceptItem<StartOrderCommand>.From(
            new StartOrderCommand { OrderId = "order-7" },
            InboxAcceptMetadata.Immediate with { Trace = new MessageTrace.Correlated("trace-2") })).ConfigureAwait(false);

        await provider.GetRequiredService<IInboxProcessor>().ProcessPendingAsync().ConfigureAwait(false);

        var instance = await sagaStore.LoadAsync<BusinessKeySagaState>(new SagaCorrelation
        {
            CorrelationId = "order-7",
            SagaDefinitionId = "order-saga"
        }).ConfigureAwait(false);

        instance.Should().NotBeNull();
        instance!.State.Step.Should().Be(2);
        instance.Version.Should().Be(2);
    }

    /// <summary>
    ///     Verifies a conflicting business-key registration fails composition.
    /// </summary>
    [Fact]
    public void StartsWith_WhenMessageMapsToAnotherDefinition_Throws()
    {
        var builder = new SagaModuleBuilder();
        builder.DefineState<BusinessKeySagaState>("order-saga");
        builder.StartsWith<StartOrderCommand>("order-saga", message => message.OrderId);

        var action = () => builder.StartsWith<StartOrderCommand>("other-saga", message => message.OrderId);

        action.Should().Throw<DurableStorageConfigurationException>();
    }

    /// <summary>
    ///     Verifies an identical business-key registration repeat is a no-op.
    /// </summary>
    [Fact]
    public void StartsWith_WhenRegistrationRepeatsIdentically_DoesNotThrow()
    {
        var builder = new SagaModuleBuilder();
        builder.DefineState<BusinessKeySagaState>("order-saga");
        Func<StartOrderCommand, string> key = message => message.OrderId;
        builder.StartsWith("order-saga", key);

        var action = () => builder.StartsWith("order-saga", key);

        action.Should().NotThrow();
    }

    /// <summary>
    ///     Verifies a business-key registration without a state type fails module validation.
    /// </summary>
    [Fact]
    public void ValidateContractMappings_WhenCorrelationDefinitionHasNoStateType_Throws()
    {
        var builder = new SagaModuleBuilder();
        builder.DefineState<BusinessKeySagaState>("order-saga");
        builder.StartsWith<StartOrderCommand>("missing-saga", message => message.OrderId);

        var action = () => builder.ValidateContractMappings();

        action.Should().Throw<DurableStorageConfigurationException>();
    }

    /// <summary>
    ///     Creates a saga processor hook with business-key registrations for one test case.
    /// </summary>
    /// <param name="serializer">The message serializer.</param>
    /// <param name="contracts">The message contract registry.</param>
    /// <param name="configure">The saga builder configuration.</param>
    /// <returns>The hook, store, and context for the test case.</returns>
    private static HookSetup CreateHook(
        SystemTextJsonMessageSerializer serializer,
        MessageContractRegistry contracts,
        Action<SagaModuleBuilder> configure)
    {
        var builder = new SagaModuleBuilder();
        configure(builder);
        builder.ValidateContractMappings();

        var store = new InMemorySagaStore(serializer);
        var context = new SagaExecutionContext();
        var hook = new SagaProcessorHook(
            store,
            builder.CollectStateTypeRegistry(),
            builder.CollectCorrelationResolver(),
            serializer,
            context,
            contracts);

        return new HookSetup(hook, store, context);
    }

    /// <summary>
    ///     The hook, store, and context for one business-key correlation test case.
    /// </summary>
    private sealed class HookSetup
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="HookSetup" /> class.
        /// </summary>
        /// <param name="hook">The saga processor hook.</param>
        /// <param name="store">The durable saga store.</param>
        /// <param name="context">The ambient saga context.</param>
        public HookSetup(SagaProcessorHook hook, InMemorySagaStore store, SagaExecutionContext context)
        {
            Hook = hook;
            Store = store;
            Context = context;
        }

        /// <summary>
        ///     Gets the saga processor hook.
        /// </summary>
        public SagaProcessorHook Hook { get; }

        /// <summary>
        ///     Gets the durable saga store.
        /// </summary>
        public InMemorySagaStore Store { get; }

        /// <summary>
        ///     Gets the ambient saga context.
        /// </summary>
        public SagaExecutionContext Context { get; }
    }

    /// <summary>
    ///     Saga state tracked for one order workflow in business-key correlation tests.
    /// </summary>
    private sealed class BusinessKeySagaState
    {
        /// <summary>
        ///     Gets or sets the current step.
        /// </summary>
        public int Step { get; set; }
    }

    /// <summary>
    ///     Message that starts the order saga under its business key.
    /// </summary>
    private sealed class StartOrderCommand
    {
        /// <summary>
        ///     Gets or sets the order business key.
        /// </summary>
        public string OrderId { get; set; } = string.Empty;
    }

    /// <summary>
    ///     Message that continues the order saga under its business key.
    /// </summary>
    private sealed class ContinueOrderCommand
    {
        /// <summary>
        ///     Gets or sets the order business key.
        /// </summary>
        public string OrderId { get; set; } = string.Empty;
    }

    /// <summary>
    ///     Message with no business-key registration.
    /// </summary>
    private sealed class LegacyCommand
    {
        /// <summary>
        ///     Gets or sets the order business key, which the hook ignores without a registration.
        /// </summary>
        public string OrderId { get; set; } = string.Empty;
    }

    /// <summary>
    ///     Processor envelope that carries the serialized payload for business-key tests.
    /// </summary>
    private sealed class BusinessKeyEnvelope : IProcessorEnvelope
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="BusinessKeyEnvelope" /> class.
        /// </summary>
        /// <param name="contractName">The contract name.</param>
        /// <param name="correlationId">The optional correlation identifier.</param>
        /// <param name="payload">The serialized message payload.</param>
        /// <param name="tenantId">The optional tenant identifier.</param>
        public BusinessKeyEnvelope(string contractName, string? correlationId, string payload, string? tenantId = null)
        {
            ContractName = contractName;
            CorrelationId = correlationId;
            Payload = payload;
            TenantId = tenantId;
        }

        /// <inheritdoc />
        public Guid MessageId { get; } = Guid.NewGuid();

        /// <inheritdoc />
        public string ContractName { get; }

        /// <inheritdoc />
        public int ContractVersion { get; } = 1;

        /// <inheritdoc />
        public string? CorrelationId { get; }

        /// <inheritdoc />
        public string? CausationId => null;

        /// <inheritdoc />
        public string? TenantId { get; }

        /// <inheritdoc />
        public string? Payload { get; }
    }

    /// <summary>
    ///     Test dispatcher that mutates saga state through <see cref="ISagaContext" />.
    /// </summary>
    private sealed class BusinessKeyMutatingDispatcher : IInboxDispatcher
    {
        /// <summary>
        ///     Gets the ambient saga context.
        /// </summary>
        private readonly ISagaContext _sagaContext;

        /// <summary>
        ///     Initializes a new instance of the <see cref="BusinessKeyMutatingDispatcher" /> class.
        /// </summary>
        /// <param name="sagaContext">The ambient saga context.</param>
        public BusinessKeyMutatingDispatcher(ISagaContext sagaContext)
        {
            _sagaContext = sagaContext;
        }

        /// <inheritdoc />
        public Task DispatchAsync(InboxEnvelope envelope, CancellationToken cancellationToken = default)
        {
            if (_sagaContext.IsActive)
            {
                var state = _sagaContext.GetState<BusinessKeySagaState>();
                state.Step++;
                _sagaContext.SetState(state);
            }

            return Task.CompletedTask;
        }
    }
}
