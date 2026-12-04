using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Orchestration;

namespace LiteBus.Storage.UnitTests.Saga;

/// <summary>
///     Verifies the saga step orchestrator runs steps in dependency order, checkpoints after every step, and either
///     completes once or holds the saga with a scheduled wakeup.
/// </summary>
public sealed class SagaOrchestratorRunnerTests
{
    /// <summary>
    ///     Verifies a pass where every step completes sends every participant command once and completes through the atomic save.
    /// </summary>
    [Fact]
    public async Task RunTrigger_WhenAllStepsComplete_CompletesOnceWithSaveAndComplete()
    {
        var setup = CreateSetup();

        await setup.Runner.RunTriggerAsync(new ErasureTrigger { WorkspaceId = "ws-1" }, null).ConfigureAwait(false);

        setup.Mediator.SentCommands.Should().Equal("books", "vat", "banking", "audit", "complete");
        setup.Orchestrator.CompleteCalls.Should().Be(1);
        setup.Store.SaveAndCompleteCalls.Should().Be(1);
        setup.Scheduler.Scheduled.Should().BeEmpty();
        setup.Scheduler.Cancelled.Should().ContainSingle();

        var instance = await setup.Store.Inner.LoadAsync<SagaOrchestration<ErasureState>>(
            TaskCorrelation("ws-1")).ConfigureAwait(false);

        instance.Should().NotBeNull();
        instance!.IsCompleted.Should().BeTrue();
        instance.Status.Should().Be(SagaStatus.Completed);
        instance.State.State.Notes.Should().Equal("books", "vat", "banking", "audit");
        instance.State.Steps.Should().OnlyContain(record => record.Status == SagaStepStatus.Completed);
        instance.State.Steps.Should().HaveCount(4);
    }

    /// <summary>
    ///     Verifies a held step holds the saga with its reason, schedules a wakeup, and the resumed pass runs only the held step.
    /// </summary>
    [Fact]
    public async Task RunTrigger_WhenStepHeld_SchedulesWakeupAndResumedPassRunsOnlyHeldStep()
    {
        var setup = CreateSetup();
        setup.Orchestrator.Script("vat", () => new StepOutcome.Held("retention-hold", TimeSpan.FromMinutes(30)));

        await setup.Runner.RunTriggerAsync(new ErasureTrigger { WorkspaceId = "ws-2" }, null).ConfigureAwait(false);

        setup.Mediator.SentCommands.Should().Equal("books", "vat", "banking", "audit");
        setup.Scheduler.Scheduled.Should().ContainSingle();
        setup.Scheduler.Scheduled[0].Delay.Should().Be(TimeSpan.FromMinutes(30));
        setup.Scheduler.Scheduled[0].Message.Should().Be(new SagaOrchestratorWakeup("workspace-erasure", "ws-2"));

        var held = await setup.Store.Inner.LoadAsync<SagaOrchestration<ErasureState>>(
            TaskCorrelation("ws-2")).ConfigureAwait(false);

        held.Should().NotBeNull();
        held!.Status.Should().Be(SagaStatus.Held);
        held.StatusReason.Should().Be("retention-hold");
        held.IsCompleted.Should().BeFalse();

        var wakeup = (SagaOrchestratorWakeup) setup.Scheduler.Scheduled[0].Message;
        setup.Mediator.SentCommands.Clear();

        await setup.Runner.ResumeAsync(wakeup, null).ConfigureAwait(false);

        setup.Mediator.SentCommands.Should().Equal("vat", "complete");
        setup.Orchestrator.CompleteCalls.Should().Be(1);
        setup.Store.SaveAndCompleteCalls.Should().Be(1);
        setup.Scheduler.Cancelled.Should().Contain(scheduledKey => scheduledKey == setup.Scheduler.Scheduled[0].Key);

        var completed = await setup.Store.Inner.LoadAsync<SagaOrchestration<ErasureState>>(
            TaskCorrelation("ws-2")).ConfigureAwait(false);

        completed.Should().NotBeNull();
        completed!.IsCompleted.Should().BeTrue();
    }

    /// <summary>
    ///     Verifies a held step blocks its dependent in the same pass while an independent step still runs.
    /// </summary>
    [Fact]
    public async Task RunTrigger_WhenDependencyHeld_SkipsDependentButRunsIndependent()
    {
        var setup = CreateSetup();
        setup.Orchestrator.Definitions.Clear();
        setup.Orchestrator.Definitions.Add(new StepDefinition("A", []));
        setup.Orchestrator.Definitions.Add(new StepDefinition("B", ["A"]));
        setup.Orchestrator.Definitions.Add(new StepDefinition("C", []));
        setup.Orchestrator.Script("A", () => new StepOutcome.Held("copy-out", TimeSpan.FromMinutes(30)));

        await setup.Runner.RunTriggerAsync(new ErasureTrigger { WorkspaceId = "ws-gate-held" }, null).ConfigureAwait(false);

        setup.Mediator.SentCommands.Should().Equal("A", "C");

        var held = await setup.Store.Inner.LoadAsync<SagaOrchestration<ErasureState>>(
            TaskCorrelation("ws-gate-held")).ConfigureAwait(false);

        held.Should().NotBeNull();
        held!.IsCompleted.Should().BeFalse();
        held.Status.Should().Be(SagaStatus.Held);
        held.StatusReason.Should().Be("copy-out");
        held.State.Steps.Should().Contain(record => record.Key == "A" && record.Status == SagaStepStatus.Held);
        held.State.Steps.Should().Contain(record => record.Key == "B" && record.Status == SagaStepStatus.Pending);
        held.State.Steps.Should().Contain(record => record.Key == "C" && record.Status == SagaStepStatus.Completed);
        setup.Scheduler.Scheduled.Should().ContainSingle();
        setup.Scheduler.Scheduled[0].Delay.Should().Be(TimeSpan.FromMinutes(30));
    }

    /// <summary>
    ///     Verifies a resumed pass runs a dependent step once its dependency completes.
    /// </summary>
    [Fact]
    public async Task Resume_WhenDependencyCompletes_RunsDependent()
    {
        var setup = CreateSetup();
        setup.Orchestrator.Definitions.Clear();
        setup.Orchestrator.Definitions.Add(new StepDefinition("A", []));
        setup.Orchestrator.Definitions.Add(new StepDefinition("B", ["A"]));
        setup.Orchestrator.Definitions.Add(new StepDefinition("C", []));
        setup.Orchestrator.Script("A", () => new StepOutcome.Held("copy-out", TimeSpan.FromMinutes(30)));

        await setup.Runner.RunTriggerAsync(new ErasureTrigger { WorkspaceId = "ws-gate-resume" }, null).ConfigureAwait(false);

        setup.Mediator.SentCommands.Should().Equal("A", "C");
        setup.Mediator.SentCommands.Clear();

        var wakeup = (SagaOrchestratorWakeup) setup.Scheduler.Scheduled[0].Message;

        await setup.Runner.ResumeAsync(wakeup, null).ConfigureAwait(false);

        setup.Mediator.SentCommands.Should().Equal("A", "B", "complete");
        setup.Orchestrator.CompleteCalls.Should().Be(1);

        var finished = await setup.Store.Inner.LoadAsync<SagaOrchestration<ErasureState>>(
            TaskCorrelation("ws-gate-resume")).ConfigureAwait(false);

        finished.Should().NotBeNull();
        finished!.IsCompleted.Should().BeTrue();
        finished.State.Steps.Should().OnlyContain(record => record.Status == SagaStepStatus.Completed);
    }

    /// <summary>
    ///     Verifies a throwing step blocks its dependent in the same pass while an independent step still runs.
    /// </summary>
    [Fact]
    public async Task RunTrigger_WhenDependencyThrows_SkipsDependent()
    {
        var setup = CreateSetup();
        setup.Orchestrator.Definitions.Clear();
        setup.Orchestrator.Definitions.Add(new StepDefinition("A", []));
        setup.Orchestrator.Definitions.Add(new StepDefinition("B", ["A"]));
        setup.Orchestrator.Definitions.Add(new StepDefinition("C", []));
        setup.Orchestrator.Script("A", () => throw new InvalidOperationException("copy-out"));

        await setup.Runner.RunTriggerAsync(new ErasureTrigger { WorkspaceId = "ws-gate-failed" }, null).ConfigureAwait(false);

        setup.Mediator.SentCommands.Should().Equal("A", "C");

        var held = await setup.Store.Inner.LoadAsync<SagaOrchestration<ErasureState>>(
            TaskCorrelation("ws-gate-failed")).ConfigureAwait(false);

        held.Should().NotBeNull();
        held!.IsCompleted.Should().BeFalse();
        held.Status.Should().Be(SagaStatus.Held);
        held.State.Steps.Should().Contain(record =>
            record.Key == "A" && record.Status == SagaStepStatus.Failed && record.Reason == "copy-out");
        held.State.Steps.Should().Contain(record => record.Key == "B" && record.Status == SagaStepStatus.Pending);
        held.State.Steps.Should().Contain(record => record.Key == "C" && record.Status == SagaStepStatus.Completed);
        setup.Scheduler.Scheduled.Should().ContainSingle();
        setup.Scheduler.Scheduled[0].Delay.Should().Be(TimeSpan.FromHours(1));
    }

    /// <summary>
    ///     Verifies a pass resumed after a crash runs only the steps that never completed.
    /// </summary>
    [Fact]
    public async Task Resume_WhenStepsCompletedBeforeCrash_ResumesAtNextStep()
    {
        var setup = CreateSetup();
        var correlation = TaskCorrelation("ws-3");

        await setup.Store.Inner.SaveAsync(
            SagaSaveItem<SagaOrchestration<ErasureState>>.From(
                correlation,
                new SagaOrchestration<ErasureState>(
                    new ErasureState { WorkspaceId = "ws-3" },
                    [
                        new SagaStepRecord("books", SagaStepStatus.Completed, null, DateTimeOffset.UtcNow),
                        new SagaStepRecord("vat", SagaStepStatus.Completed, null, DateTimeOffset.UtcNow),
                        new SagaStepRecord("banking", SagaStepStatus.Pending, null, null),
                        new SagaStepRecord("audit", SagaStepStatus.Pending, null, null)
                    ]),
                0)).ConfigureAwait(false);

        await setup.Runner.ResumeAsync(new SagaOrchestratorWakeup("workspace-erasure", "ws-3"), null).ConfigureAwait(false);

        setup.Mediator.SentCommands.Should().Equal("banking", "audit", "complete");
        setup.Orchestrator.CompleteCalls.Should().Be(1);

        var completed = await setup.Store.Inner.LoadAsync<SagaOrchestration<ErasureState>>(correlation).ConfigureAwait(false);

        completed.Should().NotBeNull();
        completed!.IsCompleted.Should().BeTrue();
    }

    /// <summary>
    ///     Verifies steps registered out of dependency order still run in the order their After edges require.
    /// </summary>
    [Fact]
    public async Task RunTrigger_WhenStepsRegisteredOutOfOrder_RunsInAfterOrder()
    {
        var setup = CreateSetup();
        setup.Orchestrator.Definitions.Clear();
        setup.Orchestrator.Definitions.Add(new StepDefinition("export", ["validate"]));
        setup.Orchestrator.Definitions.Add(new StepDefinition("validate", []));
        setup.Orchestrator.Definitions.Add(new StepDefinition("load", ["export"]));

        await setup.Runner.RunTriggerAsync(new ErasureTrigger { WorkspaceId = "ws-4" }, null).ConfigureAwait(false);

        setup.Mediator.SentCommands.Should().Equal("validate", "export", "load", "complete");
        setup.Orchestrator.CompleteCalls.Should().Be(1);
    }

    /// <summary>
    ///     Verifies a throwing step is recorded as failed with the one-hour default retry and never re-runs completed steps.
    /// </summary>
    [Fact]
    public async Task RunTrigger_WhenStepThrows_RecordsFailedWithDefaultRetryAndSkipsCompletedOnResume()
    {
        var setup = CreateSetup();
        setup.Orchestrator.Script("vat", () => throw new InvalidOperationException("boom"));
        setup.Orchestrator.Script("banking", () => new StepOutcome.Held("waiting", TimeSpan.FromMinutes(10)));

        await setup.Runner.RunTriggerAsync(new ErasureTrigger { WorkspaceId = "ws-5" }, null).ConfigureAwait(false);

        setup.Mediator.SentCommands.Should().Equal("books", "vat", "banking", "audit");
        setup.Scheduler.Scheduled.Should().ContainSingle();
        setup.Scheduler.Scheduled[0].Delay.Should().Be(TimeSpan.FromMinutes(10));

        var held = await setup.Store.Inner.LoadAsync<SagaOrchestration<ErasureState>>(
            TaskCorrelation("ws-5")).ConfigureAwait(false);

        held.Should().NotBeNull();
        held!.Status.Should().Be(SagaStatus.Held);
        held.StatusReason.Should().Be("boom");
        held.State.Steps.Should().Contain(record =>
            record.Key == "vat" && record.Status == SagaStepStatus.Failed && record.Reason == "boom");

        var wakeup = (SagaOrchestratorWakeup) setup.Scheduler.Scheduled[0].Message;
        setup.Mediator.SentCommands.Clear();

        await setup.Runner.ResumeAsync(wakeup, null).ConfigureAwait(false);

        setup.Mediator.SentCommands.Should().Equal("vat", "banking", "complete");

        var failed = await setup.Store.Inner.LoadAsync<SagaOrchestration<ErasureState>>(
            TaskCorrelation("ws-5")).ConfigureAwait(false);

        failed.Should().NotBeNull();
        failed!.IsCompleted.Should().BeTrue();
        setup.Mediator.SentCommands.Should().NotContain("books");
        setup.Mediator.SentCommands.Should().NotContain("audit");
    }

    /// <summary>
    ///     Verifies a trigger for an already completed saga sends no command and records no completion.
    /// </summary>
    [Fact]
    public async Task RunTrigger_WhenSagaAlreadyCompleted_DoesNothing()
    {
        var setup = CreateSetup();
        var correlation = TaskCorrelation("ws-6");

        await setup.Store.Inner.SaveAndCompleteAsync(
            SagaSaveItem<SagaOrchestration<ErasureState>>.From(
                correlation,
                new SagaOrchestration<ErasureState>(new ErasureState { WorkspaceId = "ws-6" }, []),
                0)).ConfigureAwait(false);

        await setup.Runner.RunTriggerAsync(new ErasureTrigger { WorkspaceId = "ws-6" }, null).ConfigureAwait(false);

        setup.Mediator.SentCommands.Should().BeEmpty();
        setup.Orchestrator.CompleteCalls.Should().Be(0);
        setup.Scheduler.Scheduled.Should().BeEmpty();
        setup.Scheduler.Cancelled.Should().BeEmpty();
        setup.Store.SaveAndCompleteCalls.Should().Be(0);
    }

    /// <summary>
    ///     Verifies a wakeup for another saga definition is rejected instead of resuming this orchestration.
    /// </summary>
    [Fact]
    public async Task Resume_WhenWakeupTargetsAnotherDefinition_Throws()
    {
        var setup = CreateSetup();

        var action = () => setup.Runner.ResumeAsync(new SagaOrchestratorWakeup("other-saga", "ws-7"), null);

        await action.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
        setup.Mediator.SentCommands.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies a trigger with a blank business key is rejected before any saga row is touched.
    /// </summary>
    [Fact]
    public async Task RunTrigger_WhenCorrelationKeyIsBlank_Throws()
    {
        var setup = CreateSetup();

        var action = () => setup.Runner.RunTriggerAsync(new ErasureTrigger { WorkspaceId = " " }, "tenant-a");

        await action.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
        setup.Mediator.SentCommands.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies an After edge that names a missing step fails composition.
    /// </summary>
    [Fact]
    public void AddOrchestrator_WhenAfterNamesMissingStep_Throws()
    {
        var builder = new SagaModuleBuilder();

        var action = () => builder.AddOrchestrator<MissingDependencyOrchestrator, ErasureState, ErasureTrigger>();

        action.Should().Throw<DurableStorageConfigurationException>();
    }

    /// <summary>
    ///     Verifies an After cycle fails composition.
    /// </summary>
    [Fact]
    public void AddOrchestrator_WhenAfterFormsCycle_Throws()
    {
        var builder = new SagaModuleBuilder();

        var action = () => builder.AddOrchestrator<CyclicOrchestrator, ErasureState, ErasureTrigger>();

        action.Should().Throw<DurableStorageConfigurationException>();
    }

    /// <summary>
    ///     Verifies an orchestrator with no steps fails composition.
    /// </summary>
    [Fact]
    public void AddOrchestrator_WhenStepsAreEmpty_Throws()
    {
        var builder = new SagaModuleBuilder();

        var action = () => builder.AddOrchestrator<EmptyOrchestrator, ErasureState, ErasureTrigger>();

        action.Should().Throw<DurableStorageConfigurationException>();
    }

    /// <summary>
    ///     Verifies registering the same orchestrator twice is a no-op while another orchestrator for the same definition conflicts.
    /// </summary>
    [Fact]
    public void AddOrchestrator_WhenRepeated_FollowsSingleConflictRule()
    {
        var builder = new SagaModuleBuilder();
        builder.UseInMemoryStorage();
        builder.AddOrchestrator<ScriptedOrchestrator, ErasureState, ErasureTrigger>();

        var repeat = () => builder.AddOrchestrator<ScriptedOrchestrator, ErasureState, ErasureTrigger>();

        repeat.Should().NotThrow();

        var conflict = () => builder.AddOrchestrator<ConflictingOrchestrator, ErasureState, ErasureTrigger>();

        conflict.Should().Throw<DurableStorageConfigurationException>();
    }

    /// <summary>
    ///     Builds the correlation for one workspace in the orchestrator saga definition.
    /// </summary>
    /// <param name="workspaceId">The workspace business key.</param>
    /// <returns>The saga correlation for the orchestrator saga definition.</returns>
    private static SagaCorrelation TaskCorrelation(string workspaceId)
    {
        return new SagaCorrelation
        {
            CorrelationId = workspaceId,
            SagaDefinitionId = "workspace-erasure"
        };
    }

    /// <summary>
    ///     Creates the orchestrator, store, scheduler, mediator, and runner for one test case.
    /// </summary>
    /// <returns>The runner test setup.</returns>
    private static RunnerSetup CreateSetup()
    {
        var serializer = new SystemTextJsonMessageSerializer();
        var inner = new InMemorySagaStore(serializer);
        var store = new CountingSagaStore(inner);
        var scheduler = new RecordingScheduler();
        var mediator = new RecordingMediator();
        var orchestrator = new ScriptedOrchestrator();
        var runner = new SagaOrchestratorRunner<ErasureState, ErasureTrigger>(
            orchestrator,
            store,
            scheduler,
            mediator);

        return new RunnerSetup(runner, orchestrator, store, scheduler, mediator);
    }

    /// <summary>
    ///     Verifies registration wires the orchestration state type and the trigger business-key starter.
    /// </summary>
    [Fact]
    public async Task AddOrchestrator_WhenRegistered_StartsInstanceFromTriggerBusinessKey()
    {
        var serializer = new SystemTextJsonMessageSerializer();
        var contracts = new MessageContractRegistry();
        contracts.Register<ErasureTrigger>("erasure-trigger");

        var builder = new SagaModuleBuilder();
        builder.UseInMemoryStorage();
        builder.AddOrchestrator<ScriptedOrchestrator, ErasureState, ErasureTrigger>();
        builder.ValidateContractMappings();

        builder.CollectStateTypeRegistry().ResolveStateType("workspace-erasure")
            .Should().Be<SagaOrchestration<ErasureState>>();

        var store = new InMemorySagaStore(serializer);
        var context = new SagaExecutionContext();
        var hook = new SagaProcessorHook(
            store,
            builder.CollectStateTypeRegistry(),
            builder.CollectCorrelationResolver(),
            serializer,
            context,
            contracts);

        var payload = await serializer.SerializeAsync(new ErasureTrigger { WorkspaceId = "ws-9" }).ConfigureAwait(false);
        var envelope = new OrchestratorTriggerEnvelope("erasure-trigger", "trace-1", payload);

        await hook.BeforeDispatchAsync(envelope).ConfigureAwait(false);
        hook.PrepareDispatchScope(envelope);

        try
        {
            context.IsActive.Should().BeTrue();
            context.Correlation.Should().Be(new SagaCorrelation
            {
                CorrelationId = "ws-9",
                SagaDefinitionId = "workspace-erasure"
            });
            context.GetState<SagaOrchestration<ErasureState>>().Should().NotBeNull();
        }
        finally
        {
            hook.AbandonDispatchScope(envelope);
        }
    }

    /// <summary>
    ///     The runner and its fakes for one orchestrator test case.
    /// </summary>
    private sealed class RunnerSetup
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="RunnerSetup" /> class.
        /// </summary>
        /// <param name="runner">The orchestrator runner under test.</param>
        /// <param name="orchestrator">The scripted orchestrator that defines the workflow.</param>
        /// <param name="store">The counting saga store decorator.</param>
        /// <param name="scheduler">The recording saga scheduler.</param>
        /// <param name="mediator">The recording command mediator.</param>
        public RunnerSetup(
            SagaOrchestratorRunner<ErasureState, ErasureTrigger> runner,
            ScriptedOrchestrator orchestrator,
            CountingSagaStore store,
            RecordingScheduler scheduler,
            RecordingMediator mediator)
        {
            Runner = runner;
            Orchestrator = orchestrator;
            Store = store;
            Scheduler = scheduler;
            Mediator = mediator;
        }

        /// <summary>
        ///     Gets the orchestrator runner under test.
        /// </summary>
        public SagaOrchestratorRunner<ErasureState, ErasureTrigger> Runner { get; }

        /// <summary>
        ///     Gets the scripted orchestrator that defines the workflow.
        /// </summary>
        public ScriptedOrchestrator Orchestrator { get; }

        /// <summary>
        ///     Gets the counting saga store decorator.
        /// </summary>
        public CountingSagaStore Store { get; }

        /// <summary>
        ///     Gets the recording saga scheduler.
        /// </summary>
        public RecordingScheduler Scheduler { get; }

        /// <summary>
        ///     Gets the recording command mediator.
        /// </summary>
        public RecordingMediator Mediator { get; }
    }

    /// <summary>
    ///     Orchestrator state tracked for one workspace erasure workflow in runner tests.
    /// </summary>
    private sealed class ErasureState
    {
        /// <summary>
        ///     Gets or sets the workspace business key.
        /// </summary>
        public string? WorkspaceId { get; set; }

        /// <summary>
        ///     Gets or sets the step keys applied to this state, in the order their steps ran.
        /// </summary>
        public List<string> Notes { get; set; } = [];
    }

    /// <summary>
    ///     Message that starts the workspace erasure workflow.
    /// </summary>
    private sealed class ErasureTrigger
    {
        /// <summary>
        ///     Gets or sets the workspace business key.
        /// </summary>
        public string WorkspaceId { get; set; } = string.Empty;
    }

    /// <summary>
    ///     Participant command sent by workflow steps in runner tests.
    /// </summary>
    private sealed class ParticipantCommand : ICommand
    {
        /// <summary>
        ///     Gets or sets the step key that sent the command.
        /// </summary>
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>
    ///     One workflow step definition with its dependency edges.
    /// </summary>
    /// <param name="Key">The stable step key.</param>
    /// <param name="After">The keys of steps that must run before this step.</param>
    private sealed record StepDefinition(string Key, string[] After);

    /// <summary>
    ///     Orchestrator with scripted per-step outcomes for runner tests.
    /// </summary>
    private sealed class ScriptedOrchestrator : ISagaOrchestrator<ErasureState, ErasureTrigger>
    {
        /// <summary>
        ///     Gets or sets the saga definition identifier that owns the orchestration rows.
        /// </summary>
        public string DefinitionId { get; set; } = "workspace-erasure";

        /// <summary>
        ///     Gets the step definitions in registration order.
        /// </summary>
        public List<StepDefinition> Definitions { get; } =
        [
            new("books", []),
            new("vat", []),
            new("banking", []),
            new("audit", [])
        ];

        /// <summary>
        ///     Gets the scripted outcomes queued per step key.
        /// </summary>
        public Dictionary<string, Queue<Func<StepOutcome>>> Scripts { get; } = new(StringComparer.Ordinal);

        /// <summary>
        ///     Queues scripted outcomes for one step key.
        /// </summary>
        /// <param name="key">The stable step key.</param>
        /// <param name="outcomes">The outcomes returned by successive attempts of the step.</param>
        public void Script(string key, params Func<StepOutcome>[] outcomes)
        {
            Scripts[key] = new Queue<Func<StepOutcome>>(outcomes);
        }

        /// <summary>
        ///     Gets the number of times the completion ran.
        /// </summary>
        public int CompleteCalls { get; private set; }

        /// <inheritdoc />
        public string SagaDefinitionId => DefinitionId;

        /// <inheritdoc />
        public string CorrelationKey(ErasureTrigger trigger)
        {
            return trigger.WorkspaceId;
        }

        /// <inheritdoc />
        public ErasureState CreateInitialState(ErasureTrigger trigger)
        {
            return new ErasureState { WorkspaceId = trigger.WorkspaceId };
        }

        /// <inheritdoc />
        public IReadOnlyList<SagaStep<ErasureState>> Steps => Definitions
            .Select(definition => new SagaStep<ErasureState>(
                definition.Key,
                (state, commands, cancellationToken) => RunStepAsync(definition.Key, state, commands, cancellationToken),
                definition.After))
            .ToList();

        /// <inheritdoc />
        public Task CompleteAsync(ErasureState state, ICommandMediator commands, CancellationToken cancellationToken)
        {
            CompleteCalls++;
            return commands.SendAsync(new ParticipantCommand { Name = "complete" }, null, cancellationToken);
        }

        /// <summary>
        ///     Runs one scripted step by sending its participant command and returning its scripted outcome.
        /// </summary>
        /// <param name="key">The stable step key.</param>
        /// <param name="state">The orchestrator state mutated in place by the step.</param>
        /// <param name="commands">The command mediator used to send the participant command.</param>
        /// <param name="cancellationToken">A token that cancels the operation.</param>
        /// <returns>The scripted outcome, or completed when the step has no script left.</returns>
        private async Task<StepOutcome> RunStepAsync(
            string key,
            ErasureState state,
            ICommandMediator commands,
            CancellationToken cancellationToken)
        {
            await commands.SendAsync(new ParticipantCommand { Name = key }, null, cancellationToken).ConfigureAwait(false);
            state.Notes.Add(key);

            if (Scripts.TryGetValue(key, out var script) && script.Count > 0)
            {
                return script.Dequeue()();
            }

            return new StepOutcome.Completed();
        }
    }

    /// <summary>
    ///     Orchestrator whose step runs after a missing step.
    /// </summary>
    private sealed class MissingDependencyOrchestrator : ISagaOrchestrator<ErasureState, ErasureTrigger>
    {
        /// <inheritdoc />
        public string SagaDefinitionId => "bad-missing";

        /// <inheritdoc />
        public string CorrelationKey(ErasureTrigger trigger)
        {
            return trigger.WorkspaceId;
        }

        /// <inheritdoc />
        public ErasureState CreateInitialState(ErasureTrigger trigger)
        {
            return new ErasureState { WorkspaceId = trigger.WorkspaceId };
        }

        /// <inheritdoc />
        public IReadOnlyList<SagaStep<ErasureState>> Steps =>
        [
            new("only", (_, _, _) => Task.FromResult<StepOutcome>(new StepOutcome.Completed()), ["ghost"])
        ];

        /// <inheritdoc />
        public Task CompleteAsync(ErasureState state, ICommandMediator commands, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     Orchestrator whose steps form an After cycle.
    /// </summary>
    private sealed class CyclicOrchestrator : ISagaOrchestrator<ErasureState, ErasureTrigger>
    {
        /// <inheritdoc />
        public string SagaDefinitionId => "bad-cycle";

        /// <inheritdoc />
        public string CorrelationKey(ErasureTrigger trigger)
        {
            return trigger.WorkspaceId;
        }

        /// <inheritdoc />
        public ErasureState CreateInitialState(ErasureTrigger trigger)
        {
            return new ErasureState { WorkspaceId = trigger.WorkspaceId };
        }

        /// <inheritdoc />
        public IReadOnlyList<SagaStep<ErasureState>> Steps =>
        [
            new("first", (_, _, _) => Task.FromResult<StepOutcome>(new StepOutcome.Completed()), ["second"]),
            new("second", (_, _, _) => Task.FromResult<StepOutcome>(new StepOutcome.Completed()), ["first"])
        ];

        /// <inheritdoc />
        public Task CompleteAsync(ErasureState state, ICommandMediator commands, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     Orchestrator that defines no steps.
    /// </summary>
    private sealed class EmptyOrchestrator : ISagaOrchestrator<ErasureState, ErasureTrigger>
    {
        /// <inheritdoc />
        public string SagaDefinitionId => "bad-empty";

        /// <inheritdoc />
        public string CorrelationKey(ErasureTrigger trigger)
        {
            return trigger.WorkspaceId;
        }

        /// <inheritdoc />
        public ErasureState CreateInitialState(ErasureTrigger trigger)
        {
            return new ErasureState { WorkspaceId = trigger.WorkspaceId };
        }

        /// <inheritdoc />
        public IReadOnlyList<SagaStep<ErasureState>> Steps => [];

        /// <inheritdoc />
        public Task CompleteAsync(ErasureState state, ICommandMediator commands, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     Orchestrator that conflicts with the scripted orchestrator on the saga definition identifier.
    /// </summary>
    private sealed class ConflictingOrchestrator : ISagaOrchestrator<ErasureState, ErasureTrigger>
    {
        /// <inheritdoc />
        public string SagaDefinitionId => "workspace-erasure";

        /// <inheritdoc />
        public string CorrelationKey(ErasureTrigger trigger)
        {
            return trigger.WorkspaceId;
        }

        /// <inheritdoc />
        public ErasureState CreateInitialState(ErasureTrigger trigger)
        {
            return new ErasureState { WorkspaceId = trigger.WorkspaceId };
        }

        /// <inheritdoc />
        public IReadOnlyList<SagaStep<ErasureState>> Steps =>
        [
            new("other", (_, _, _) => Task.FromResult<StepOutcome>(new StepOutcome.Completed()), [])
        ];

        /// <inheritdoc />
        public Task CompleteAsync(ErasureState state, ICommandMediator commands, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     Command mediator that records sent participant commands for runner tests.
    /// </summary>
    private sealed class RecordingMediator : ICommandMediator
    {
        /// <summary>
        ///     Gets the step keys sent through the mediator, in send order.
        /// </summary>
        public List<string> SentCommands { get; } = [];

        /// <inheritdoc />
        public Task SendAsync(ICommand command, CommandMediationSettings? commandMediationSettings = null, CancellationToken cancellationToken = default)
        {
            SentCommands.Add(command is ParticipantCommand participant ? participant.Name : command.GetType().Name);
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task<TCommandResult> SendAsync<TCommandResult>(
            ICommand<TCommandResult> command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("Runner tests only send commands without results.");
        }

        /// <inheritdoc />
        public Task<MediationResult> TrySendAsync(
            ICommand command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("Runner tests only send commands without results.");
        }

        /// <inheritdoc />
        public Task<MediationResult<TCommandResult>> TrySendAsync<TCommandResult>(
            ICommand<TCommandResult> command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("Runner tests only send commands without results.");
        }

        /// <inheritdoc />
        public Task<MediationDecision> EvaluateAsync(
            ICommand command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("Runner tests only send commands without results.");
        }
    }

    /// <summary>
    ///     Scheduler that records scheduled and cancelled wakeups for runner tests.
    /// </summary>
    private sealed class RecordingScheduler : ISagaScheduler
    {
        /// <summary>
        ///     Gets the scheduled wakeups in schedule order.
        /// </summary>
        public List<ScheduledWakeup> Scheduled { get; } = [];

        /// <summary>
        ///     Gets the cancelled schedule keys in cancellation order.
        /// </summary>
        public List<string> Cancelled { get; } = [];

        /// <inheritdoc />
        public Task ScheduleAfterAsync<TMessage>(
            TMessage message,
            TimeSpan delay,
            string key,
            CancellationToken cancellationToken = default)
            where TMessage : notnull
        {
            Scheduled.Add(new ScheduledWakeup(message, delay, key));
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task CancelScheduledAsync(string key, CancellationToken cancellationToken = default)
        {
            Cancelled.Add(key);
            return Task.CompletedTask;
        }

        /// <summary>
        ///     One recorded scheduled wakeup.
        /// </summary>
        /// <param name="Message">The wakeup message that was scheduled.</param>
        /// <param name="Delay">The delay the wakeup was scheduled with.</param>
        /// <param name="Key">The stable schedule key the wakeup was scheduled under.</param>
        public sealed record ScheduledWakeup(object Message, TimeSpan Delay, string Key);
    }

    /// <summary>
    ///     Saga store decorator that counts persistence calls for runner tests.
    /// </summary>
    private sealed class CountingSagaStore : ISagaStore
    {
        /// <summary>
        ///     The wrapped saga store.
        /// </summary>
        private readonly ISagaStore _inner;

        /// <summary>
        ///     Initializes a new instance of the <see cref="CountingSagaStore" /> class.
        /// </summary>
        /// <param name="inner">The wrapped saga store.</param>
        public CountingSagaStore(ISagaStore inner)
        {
            _inner = inner;
        }

        /// <summary>
        ///     Gets the wrapped saga store.
        /// </summary>
        public ISagaStore Inner => _inner;

        /// <summary>
        ///     Gets the number of atomic save-and-complete writes.
        /// </summary>
        public int SaveAndCompleteCalls { get; private set; }

        /// <inheritdoc />
        public Task<SagaInstance<TState>?> LoadAsync<TState>(
            SagaCorrelation correlation,
            CancellationToken cancellationToken = default)
            where TState : class, new()
        {
            return _inner.LoadAsync<TState>(correlation, cancellationToken);
        }

        /// <inheritdoc />
        public Task SaveAsync<TState>(
            SagaSaveItem<TState> item,
            CancellationToken cancellationToken = default)
            where TState : class, new()
        {
            return _inner.SaveAsync(item, cancellationToken);
        }

        /// <inheritdoc />
        public Task SaveAndCompleteAsync<TState>(
            SagaSaveItem<TState> item,
            CancellationToken cancellationToken = default)
            where TState : class, new()
        {
            SaveAndCompleteCalls++;
            return _inner.SaveAndCompleteAsync(item, cancellationToken);
        }

        /// <inheritdoc />
        public Task CompleteAsync(SagaCompleteItem item, CancellationToken cancellationToken = default)
        {
            return _inner.CompleteAsync(item, cancellationToken);
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<SagaInstanceSummary>> QueryAsync(
            SagaQueryFilter filter,
            CancellationToken cancellationToken = default)
        {
            return _inner.QueryAsync(filter, cancellationToken);
        }

        /// <inheritdoc />
        public Task<int> PurgeAsync(SagaPurgeFilter filter, CancellationToken cancellationToken = default)
        {
            return _inner.PurgeAsync(filter, cancellationToken);
        }
    }

    /// <summary>
    ///     Processor envelope that carries the serialized trigger payload for orchestrator wiring tests.
    /// </summary>
    private sealed class OrchestratorTriggerEnvelope : IProcessorEnvelope
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="OrchestratorTriggerEnvelope" /> class.
        /// </summary>
        /// <param name="contractName">The contract name.</param>
        /// <param name="correlationId">The optional correlation identifier.</param>
        /// <param name="payload">The serialized message payload.</param>
        public OrchestratorTriggerEnvelope(string contractName, string? correlationId, string payload)
        {
            ContractName = contractName;
            CorrelationId = correlationId;
            Payload = payload;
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
        public string? TenantId => null;

        /// <inheritdoc />
        public string? Payload { get; }
    }
}
