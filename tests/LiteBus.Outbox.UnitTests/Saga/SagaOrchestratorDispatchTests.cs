using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Events;
using LiteBus.Events.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Dispatch.InProcess;
using LiteBus.Outbox.Storage.InMemory;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Orchestration;
using LiteBus.Saga.OutboxIntegration;
using LiteBus.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Outbox.UnitTests.Saga;

/// <summary>
///     Verifies the framework-owned orchestrator dispatch: a trigger delivered by the outbox or published through the
///     event mediator reaches its runner with no application handler, a delivered wakeup resumes from the checkpoint,
///     and a wakeup for an unknown definition is ignored.
/// </summary>
[Collection("Sequential")]
public sealed class SagaOrchestratorDispatchTests : LiteBusTestBase
{
    /// <summary>
    ///     The contract name of the trigger event that starts the test orchestration.
    /// </summary>
    private const string TriggerContract = "tests.saga.erase-trigger";

    /// <summary>
    ///     The saga definition identifier owned by the test orchestrator.
    /// </summary>
    private const string SagaDefinitionId = "test-erasure";

    /// <summary>
    ///     Verifies a trigger delivered by the outbox runs the orchestrator pass with no application handler.
    /// </summary>
    [Fact]
    public async Task TriggerDeliveredByOutbox_WhenProcessed_ShouldRunOrchestratorToCompletion()
    {
        var composition = BuildComposition();

        await composition.Outbox.EnqueueAsync(
                OutboxEnqueueItem<EraseTrigger>.From(
                    new EraseTrigger("ws-outbox"),
                    OutboxEnqueueMetadata.Immediate with
                    {
                        Trace = new MessageTrace.Correlated("trace-outbox")
                    }),
                CancellationToken.None)
            .ConfigureAwait(false);

        var result = await composition.Processor.ProcessPendingAsync(CancellationToken.None)
            .ConfigureAwait(false);

        result.SucceededCount.Should().Be(1);
        composition.Delivered.Commands.Should().Equal("books", "vat", "complete");

        var loaded = await composition.SagaStore.LoadAsync<SagaOrchestration<EraseState>>(
                ErasureCorrelation("ws-outbox", null),
                CancellationToken.None)
            .ConfigureAwait(false);

        loaded.Should().NotBeNull();
        loaded!.IsCompleted.Should().BeTrue();
        loaded.State.State.WorkspaceId.Should().Be("ws-outbox");
        loaded.State.Steps.Should().OnlyContain(record => record.Status == SagaStepStatus.Completed);
    }

    /// <summary>
    ///     Verifies a trigger published through the event mediator reaches its runner without a durable envelope.
    /// </summary>
    [Fact]
    public async Task TriggerPublishedThroughEventMediator_WhenNoEnvelopeExists_ShouldReachRunner()
    {
        var composition = BuildComposition();

        await composition.Provider.GetRequiredService<IEventMediator>()
            .PublishAsync(new EraseTrigger("ws-mediator"), cancellationToken: CancellationToken.None)
            .ConfigureAwait(false);

        composition.Delivered.Commands.Should().Equal("books", "vat", "complete");

        var loaded = await composition.SagaStore.LoadAsync<SagaOrchestration<EraseState>>(
                ErasureCorrelation("ws-mediator", null),
                CancellationToken.None)
            .ConfigureAwait(false);

        loaded.Should().NotBeNull();
        loaded!.IsCompleted.Should().BeTrue();
        loaded.Correlation.TenantId.Should().BeNull();
    }

    /// <summary>
    ///     Verifies a held step schedules a wakeup and the delivered wakeup resumes from the checkpoint.
    /// </summary>
    [Fact]
    public async Task HeldStep_WhenWakeupDeliveredLater_ShouldResumeFromCheckpoint()
    {
        var composition = BuildComposition();

        await composition.Outbox.EnqueueAsync(
                OutboxEnqueueItem<EraseTrigger>.From(
                    new EraseTrigger("ws-held", HoldVat: true),
                    OutboxEnqueueMetadata.Immediate with
                    {
                        Trace = new MessageTrace.Correlated("trace-held")
                    }),
                CancellationToken.None)
            .ConfigureAwait(false);

        await composition.Processor.ProcessPendingAsync(CancellationToken.None)
            .ConfigureAwait(false);

        composition.Delivered.Commands.Should().Equal("books", "vat");

        var held = await composition.SagaStore.LoadAsync<SagaOrchestration<EraseState>>(
                ErasureCorrelation("ws-held", null),
                CancellationToken.None)
            .ConfigureAwait(false);

        held.Should().NotBeNull();
        held!.IsCompleted.Should().BeFalse();
        held.Status.Should().Be(SagaStatus.Held);
        composition.Delivered.Commands.Clear();

        composition.Clock.Advance(TimeSpan.FromMinutes(31));
        await composition.Processor.ProcessPendingAsync(CancellationToken.None)
            .ConfigureAwait(false);

        composition.Delivered.Commands.Should().Equal("vat", "complete");

        var completed = await composition.SagaStore.LoadAsync<SagaOrchestration<EraseState>>(
                ErasureCorrelation("ws-held", null),
                CancellationToken.None)
            .ConfigureAwait(false);

        completed.Should().NotBeNull();
        completed!.IsCompleted.Should().BeTrue();
    }

    /// <summary>
    ///     Verifies the same business key under two tenants drives two isolated orchestration rows.
    /// </summary>
    [Fact]
    public async Task TriggerDeliveredByOutbox_WhenTenantsDiffer_ShouldIsolateRowsByTenant()
    {
        var composition = BuildComposition();

        await composition.Outbox.EnqueueAsync(
                OutboxEnqueueItem<EraseTrigger>.From(
                    new EraseTrigger("ws-tenant"),
                    OutboxEnqueueMetadata.Immediate with
                    {
                        Trace = new MessageTrace.Correlated("trace-tenant-a"),
                        Tenant = new TenantScope.Isolated("tenant-a")
                    }),
                CancellationToken.None)
            .ConfigureAwait(false);
        await composition.Outbox.EnqueueAsync(
                OutboxEnqueueItem<EraseTrigger>.From(
                    new EraseTrigger("ws-tenant"),
                    OutboxEnqueueMetadata.Immediate with
                    {
                        Trace = new MessageTrace.Correlated("trace-tenant-b"),
                        Tenant = new TenantScope.Isolated("tenant-b")
                    }),
                CancellationToken.None)
            .ConfigureAwait(false);

        var result = await composition.Processor.ProcessPendingAsync(CancellationToken.None)
            .ConfigureAwait(false);

        result.SucceededCount.Should().Be(2);
        composition.Delivered.Commands.Should().HaveCount(6);

        var tenantA = await composition.SagaStore.LoadAsync<SagaOrchestration<EraseState>>(
                ErasureCorrelation("ws-tenant", "tenant-a"),
                CancellationToken.None)
            .ConfigureAwait(false);
        var tenantB = await composition.SagaStore.LoadAsync<SagaOrchestration<EraseState>>(
                ErasureCorrelation("ws-tenant", "tenant-b"),
                CancellationToken.None)
            .ConfigureAwait(false);

        tenantA.Should().NotBeNull();
        tenantA!.IsCompleted.Should().BeTrue();
        tenantB.Should().NotBeNull();
        tenantB!.IsCompleted.Should().BeTrue();
        tenantA.State.State.WorkspaceId.Should().Be("ws-tenant");
    }

    /// <summary>
    ///     Verifies a wakeup naming a saga definition no orchestrator owns is ignored without a saga row.
    /// </summary>
    [Fact]
    public async Task WakeupForUnknownDefinition_WhenDelivered_ShouldBeIgnored()
    {
        var composition = BuildComposition();

        await composition.Outbox.EnqueueAsync(
                OutboxEnqueueItem<SagaOrchestratorWakeup>.From(
                    new SagaOrchestratorWakeup("unknown-definition", "ws-unknown"),
                    OutboxEnqueueMetadata.Immediate with
                    {
                        Trace = new MessageTrace.Correlated("trace-unknown")
                    }),
                CancellationToken.None)
            .ConfigureAwait(false);

        var result = await composition.Processor.ProcessPendingAsync(CancellationToken.None)
            .ConfigureAwait(false);

        result.SucceededCount.Should().Be(1);
        composition.Delivered.Commands.Should().BeEmpty();

        var rows = await composition.SagaStore.QueryAsync(
                new SagaQueryFilter { Take = 10 },
                CancellationToken.None)
            .ConfigureAwait(false);

        rows.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies a held step triggered with an explicit tenant outside an ambient context stamps the tenant on the
    ///     wakeup envelope and resumes the tenant-scoped row when the wakeup delivers.
    /// </summary>
    [Fact]
    public async Task HeldStep_WhenTriggeredWithExplicitTenantOutsideAmbientContext_ShouldStampWakeupTenantAndResume()
    {
        var composition = BuildComposition();
        var runner = composition.Provider.GetRequiredService<SagaOrchestratorRunner<EraseState, EraseTrigger>>();
        var outboxStore = composition.Provider.GetRequiredService<InMemoryOutboxStore>();

        AmbientExecutionContext.ResetForTesting();
        AmbientExecutionContext.HasCurrent.Should().BeFalse();

        await runner.RunTriggerAsync(
                new EraseTrigger("ws-explicit-tenant", HoldVat: true),
                "tenant-explicit",
                CancellationToken.None)
            .ConfigureAwait(false);

        var pendingWakeups = outboxStore.GetAll(OutboxStatus.Pending, SagaOrchestratorWakeup.ContractName);
        pendingWakeups.Should().ContainSingle();
        pendingWakeups[0].TenantId.Should().Be("tenant-explicit");

        var held = await composition.SagaStore.LoadAsync<SagaOrchestration<EraseState>>(
                ErasureCorrelation("ws-explicit-tenant", "tenant-explicit"),
                CancellationToken.None)
            .ConfigureAwait(false);

        held.Should().NotBeNull();
        held!.Status.Should().Be(SagaStatus.Held);

        composition.Delivered.Commands.Clear();
        composition.Clock.Advance(TimeSpan.FromMinutes(31));

        var result = await composition.Processor.ProcessPendingAsync(CancellationToken.None)
            .ConfigureAwait(false);

        result.SucceededCount.Should().Be(1);
        composition.Delivered.Commands.Should().Equal("vat", "complete");

        var completed = await composition.SagaStore.LoadAsync<SagaOrchestration<EraseState>>(
                ErasureCorrelation("ws-explicit-tenant", "tenant-explicit"),
                CancellationToken.None)
            .ConfigureAwait(false);

        completed.Should().NotBeNull();
        completed!.IsCompleted.Should().BeTrue();
    }

    /// <summary>
    ///     Verifies a wakeup published through the event mediator without a durable envelope uses its message tenant
    ///     to resume the tenant-scoped saga row.
    /// </summary>
    [Fact]
    public async Task WakeupWithTenantId_WhenPublishedThroughEventMediatorWithoutEnvelope_ShouldPreferMessageTenant()
    {
        var composition = BuildComposition();
        var runner = composition.Provider.GetRequiredService<SagaOrchestratorRunner<EraseState, EraseTrigger>>();

        await runner.RunTriggerAsync(
                new EraseTrigger("ws-mediator-tenant", HoldVat: true),
                "tenant-msg",
                CancellationToken.None)
            .ConfigureAwait(false);

        composition.Delivered.Commands.Clear();

        await composition.Provider.GetRequiredService<IEventMediator>()
            .PublishAsync(
                new SagaOrchestratorWakeup(SagaDefinitionId, "ws-mediator-tenant", "tenant-msg"),
                cancellationToken: CancellationToken.None)
            .ConfigureAwait(false);

        composition.Delivered.Commands.Should().Equal("vat", "complete");

        var completed = await composition.SagaStore.LoadAsync<SagaOrchestration<EraseState>>(
                ErasureCorrelation("ws-mediator-tenant", "tenant-msg"),
                CancellationToken.None)
            .ConfigureAwait(false);

        completed.Should().NotBeNull();
        completed!.IsCompleted.Should().BeTrue();
    }

    /// <summary>
    ///     Verifies legacy wakeup payloads without a tenant property deserialize with a null tenant identifier.
    /// </summary>
    [Fact]
    public async Task SagaOrchestratorWakeup_WhenDeserializedWithoutTenantId_ShouldDefaultTenantToNull()
    {
        var serializer = new SystemTextJsonMessageSerializer();
        const string legacyJson = """{"SagaDefinitionId":"test-erasure","CorrelationKey":"ws-legacy"}""";

        var wakeup = await serializer.DeserializeAsync(
                typeof(SagaOrchestratorWakeup),
                legacyJson,
                CancellationToken.None)
            .ConfigureAwait(false) as SagaOrchestratorWakeup;

        wakeup.Should().NotBeNull();
        wakeup!.SagaDefinitionId.Should().Be("test-erasure");
        wakeup.CorrelationKey.Should().Be("ws-legacy");
        wakeup.TenantId.Should().BeNull();
    }

    /// <summary>
    ///     Builds the correlation for one workspace in the test orchestrator saga definition.
    /// </summary>
    /// <param name="workspaceId">The workspace business key.</param>
    /// <param name="tenantId">The tenant identifier, or <see langword="null" /> for an unscoped saga.</param>
    /// <returns>The saga correlation for the test orchestrator saga definition.</returns>
    private static SagaCorrelation ErasureCorrelation(string workspaceId, string? tenantId)
    {
        return new SagaCorrelation
        {
            CorrelationId = workspaceId,
            SagaDefinitionId = SagaDefinitionId,
            TenantId = tenantId
        };
    }

    /// <summary>
    ///     Builds an isolated outbox composition with a composed step orchestrator and a manual clock.
    /// </summary>
    /// <returns>The provider, services, clock, and recorders for one test.</returns>
    private static ErasureComposition BuildComposition()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 6, 6, 8, 0, 0, TimeSpan.Zero));
        var delivered = new DeliveredCommands();

        var services = new ServiceCollection();
        services.AddSingleton(delivered);
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(messaging => messaging.UseTimeProvider(clock));

            registry.AddEvents(builder =>
            {
                builder.Register<EraseTrigger>();
            });

            registry.AddCommands(builder =>
            {
                builder.Register<EraseParticipantCommand>();
                builder.Register<EraseParticipantCommandHandler>();
            });

            registry.AddOutbox(outbox =>
            {
                outbox.Contracts.Register<EraseTrigger>(TriggerContract);

                outbox.UseProcessorOptions(new OutboxProcessorOptions
                {
                    BatchSize = 10,
                    LeaseOwner = "saga-dispatch-tests",
                    DispatcherConcurrency = 1,
                    Retry = new RetryOptions { UseJitter = false }
                });

                outbox.UseInMemoryStorage(storage => storage.UseTimeProvider(clock));
                outbox.UseInProcessDispatch();
                outbox.EnableSaga(saga =>
                {
                    saga.AddOrchestrator<EraseOrchestrator, EraseState, EraseTrigger>();
                    saga.UseInMemoryStorage();
                });
            });
        });

        var provider = services.BuildServiceProvider();

        return new ErasureComposition(
            provider,
            provider.GetRequiredService<IOutboxProcessor>(),
            provider.GetRequiredService<IOutbox>(),
            provider.GetRequiredService<ISagaStore>(),
            clock,
            delivered);
    }

    /// <summary>
    ///     The composed services and recorders for one dispatch test.
    /// </summary>
    /// <param name="Provider">The composed service provider.</param>
    /// <param name="Processor">The outbox processor that delivers triggers and wakeups.</param>
    /// <param name="Outbox">The writer used to enqueue triggers and wakeups.</param>
    /// <param name="SagaStore">The saga store holding the orchestration rows.</param>
    /// <param name="Clock">The manual clock that advances scheduled wakeups.</param>
    /// <param name="Delivered">The participant commands observed by the tests.</param>
    private sealed record ErasureComposition(
        IServiceProvider Provider,
        IOutboxProcessor Processor,
        IOutbox Outbox,
        ISagaStore SagaStore,
        ManualTimeProvider Clock,
        DeliveredCommands Delivered);

    /// <summary>
    ///     The orchestrator state tracked for one workspace erasure workflow in dispatch tests.
    /// </summary>
    private sealed class EraseState
    {
        /// <summary>
        ///     Gets or sets the workspace business key.
        /// </summary>
        public string? WorkspaceId { get; set; }

        /// <summary>
        ///     Gets or sets whether the vat step holds on its first attempt, so the resumed pass completes it.
        /// </summary>
        public bool HoldVat { get; set; }

        /// <summary>
        ///     Gets or sets how many times the vat step ran.
        /// </summary>
        public int VatAttempts { get; set; }
    }

    /// <summary>
    ///     Trigger that starts the workspace erasure workflow.
    /// </summary>
    /// <param name="WorkspaceId">The workspace business key.</param>
    /// <param name="HoldVat">Whether the vat step holds on its first attempt.</param>
    private sealed record EraseTrigger(string WorkspaceId, bool HoldVat = false) : IEvent;

    /// <summary>
    ///     Participant command sent by workflow steps in dispatch tests.
    /// </summary>
    /// <param name="Name">The step key that sent the command.</param>
    private sealed record EraseParticipantCommand(string Name) : ICommand;

    /// <summary>
    ///     Records the participant commands observed by the dispatch tests.
    /// </summary>
    private sealed class DeliveredCommands
    {
        /// <summary>
        ///     Gets the participant command names in send order.
        /// </summary>
        public List<string> Commands { get; } = [];
    }

    /// <summary>
    ///     Records participant commands for the dispatch tests.
    /// </summary>
    private sealed class EraseParticipantCommandHandler : ICommandHandler<EraseParticipantCommand>
    {
        /// <summary>
        ///     The deliveries recorded by the test.
        /// </summary>
        private readonly DeliveredCommands _delivered;

        /// <summary>
        ///     Initializes a new instance of the <see cref="EraseParticipantCommandHandler" /> class.
        /// </summary>
        /// <param name="delivered">The deliveries recorded by the test.</param>
        public EraseParticipantCommandHandler(DeliveredCommands delivered)
        {
            _delivered = delivered;
        }

        /// <inheritdoc />
        public Task HandleAsync(EraseParticipantCommand message, CancellationToken cancellationToken = default)
        {
            _delivered.Commands.Add(message.Name);
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     Step orchestrator with a vat step that holds on its first attempt and completes on resume.
    /// </summary>
    private sealed class EraseOrchestrator : ISagaOrchestrator<EraseState, EraseTrigger>
    {
        /// <inheritdoc />
        public string SagaDefinitionId => SagaOrchestratorDispatchTests.SagaDefinitionId;

        /// <inheritdoc />
        public string CorrelationKey(EraseTrigger trigger)
        {
            return trigger.WorkspaceId;
        }

        /// <inheritdoc />
        public EraseState CreateInitialState(EraseTrigger trigger)
        {
            return new EraseState { WorkspaceId = trigger.WorkspaceId, HoldVat = trigger.HoldVat };
        }

        /// <inheritdoc />
        public IReadOnlyList<SagaStep<EraseState>> Steps =>
        [
            new(
                "books",
                static async (state, commands, cancellationToken) =>
                {
                    await commands.SendAsync(new EraseParticipantCommand("books"), null, cancellationToken).ConfigureAwait(false);
                    return new StepOutcome.Completed();
                },
                []),
            new(
                "vat",
                static async (state, commands, cancellationToken) =>
                {
                    await commands.SendAsync(new EraseParticipantCommand("vat"), null, cancellationToken).ConfigureAwait(false);
                    state.VatAttempts++;

                    if (state.HoldVat && state.VatAttempts == 1)
                    {
                        return new StepOutcome.Held("retention-hold", TimeSpan.FromMinutes(30));
                    }

                    return new StepOutcome.Completed();
                },
                ["books"])
        ];

        /// <inheritdoc />
        public Task CompleteAsync(EraseState state, ICommandMediator commands, CancellationToken cancellationToken)
        {
            return commands.SendAsync(new EraseParticipantCommand("complete"), null, cancellationToken);
        }
    }
}
