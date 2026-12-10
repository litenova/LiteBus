using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Orchestration;

namespace LiteBus.Storage.UnitTests.Saga;

/// <summary>
///     Verifies orchestrator faulted outcomes, retry-delay normalization, tenant and cause stamping, and
///     per-correlation pass serialization.
/// </summary>
public sealed class SagaOrchestratorFaultedAndRetryTests
{
    /// <summary>
    ///     Verifies a faulted step ends the saga terminally with its reason and no scheduled wakeup.
    /// </summary>
    [Fact]
    public async Task RunTrigger_WhenStepFaults_ShouldPersistFaultedAndStop()
    {
        var setup = CreateSetup();
        setup.Orchestrator.Script("first", () => new StepOutcome.Faulted(
            new InvalidOperationException("boom"),
            "payment-fault"));

        await setup.Runner.RunTriggerAsync(new TestTrigger { WorkspaceId = "ws-faulted" }, null)
            .ConfigureAwait(false);

        setup.Mediator.SentCommands.Should().Equal("first");
        setup.Orchestrator.CompleteCalls.Should().Be(0);
        setup.Scheduler.Scheduled.Should().BeEmpty();
        setup.Scheduler.Cancelled.Should().ContainSingle();

        var faulted = await setup.Store.LoadAsync<SagaOrchestration<TestState>>(
            CreateCorrelation("ws-faulted")).ConfigureAwait(false);

        faulted.Should().NotBeNull();
        faulted!.Status.Should().Be(SagaStatus.Faulted);
        faulted.StatusReason.Should().Be("payment-fault");
        faulted.IsCompleted.Should().BeFalse();
        faulted.State.Steps.Should().Contain(record =>
            record.Key == "first" && record.Status == SagaStepStatus.Faulted && record.Reason == "payment-fault");
        faulted.State.Steps.Should().Contain(record =>
            record.Key == "second" && record.Status == SagaStepStatus.Pending);

        setup.Mediator.SentCommands.Clear();

        await setup.Runner.ResumeAsync(new SagaOrchestratorWakeup("test-saga", "ws-faulted"), null)
            .ConfigureAwait(false);

        setup.Mediator.SentCommands.Should().BeEmpty();
        setup.Orchestrator.CompleteCalls.Should().Be(0);
    }

    /// <summary>
    ///     Verifies a held step with a negative retry delay schedules the default retry delay instead.
    /// </summary>
    [Fact]
    public async Task RunTrigger_WhenHeldRetryAfterIsNegative_ShouldScheduleDefaultDelay()
    {
        var setup = CreateSetup();
        setup.Orchestrator.Script("first", () => new StepOutcome.Held("waiting", TimeSpan.FromMinutes(-5)));

        await setup.Runner.RunTriggerAsync(new TestTrigger { WorkspaceId = "ws-negative" }, null)
            .ConfigureAwait(false);

        setup.Scheduler.Scheduled.Should().ContainSingle();
        setup.Scheduler.Scheduled[0].Delay.Should().Be(TimeSpan.FromHours(1));

        var held = await setup.Store.LoadAsync<SagaOrchestration<TestState>>(
            CreateCorrelation("ws-negative")).ConfigureAwait(false);

        held.Should().NotBeNull();
        held!.Status.Should().Be(SagaStatus.Held);
        held.StatusReason.Should().Be("waiting");
    }

    /// <summary>
    ///     Verifies a failed step with a zero retry delay schedules the default retry delay instead of waking immediately.
    /// </summary>
    [Fact]
    public async Task RunTrigger_WhenFailedRetryAfterIsZero_ShouldScheduleDefaultDelay()
    {
        var setup = CreateSetup();
        setup.Orchestrator.Script("first", () => new StepOutcome.Failed(
            new InvalidOperationException("boom"),
            TimeSpan.Zero));

        await setup.Runner.RunTriggerAsync(new TestTrigger { WorkspaceId = "ws-zero" }, null)
            .ConfigureAwait(false);

        setup.Scheduler.Scheduled.Should().ContainSingle();
        setup.Scheduler.Scheduled[0].Delay.Should().Be(TimeSpan.FromHours(1));

        var held = await setup.Store.LoadAsync<SagaOrchestration<TestState>>(
            CreateCorrelation("ws-zero")).ConfigureAwait(false);

        held.Should().NotBeNull();
        held!.Status.Should().Be(SagaStatus.Held);
    }

    /// <summary>
    ///     Verifies step and completion commands carry the saga tenant identity and saga cause.
    /// </summary>
    [Fact]
    public async Task RunTrigger_WithTenant_ShouldStampIdentityAndSagaCauseOnEverySend()
    {
        var setup = CreateSetup();

        await setup.Runner.RunTriggerAsync(new TestTrigger { WorkspaceId = "ws-tenant" }, "tenant-a")
            .ConfigureAwait(false);

        setup.Mediator.Sends.Should().HaveCount(3);
        setup.Mediator.Sends.Should().OnlyContain(send => send.TenantId == "tenant-a");
        setup.Mediator.Sends.Should().OnlyContain(send => send.Cause != null);
        setup.Mediator.Sends.Should().OnlyContain(send => send.Cause!.Source == MediationCauseSource.Saga);
        setup.Mediator.Sends.Should().OnlyContain(send => send.Cause!.CorrelationId == "ws-tenant");
        setup.Mediator.Sends[0].Cause!.CausationId.Should().Be("first");
        setup.Mediator.Sends[1].Cause!.CausationId.Should().Be("second");
        setup.Mediator.Sends[2].Name.Should().Be("complete");
        setup.Mediator.Sends[2].Cause!.CausationId.Should().Be("complete");
    }

    /// <summary>
    ///     Verifies two concurrent triggers for one correlation run one pass, so steps and completion run once.
    /// </summary>
    [Fact]
    public async Task RunTrigger_WhenConcurrentForSameCorrelation_ShouldSerializePasses()
    {
        var setup = CreateSetup();
        var stepEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseStep = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        setup.Orchestrator.BlockFirstStep(stepEntered, releaseStep);

        var first = setup.Runner.RunTriggerAsync(new TestTrigger { WorkspaceId = "ws-concurrent" }, null);
        await stepEntered.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);

        var second = setup.Runner.RunTriggerAsync(new TestTrigger { WorkspaceId = "ws-concurrent" }, null);

        using var delayCancellation = new CancellationTokenSource();
        var delay = Task.Delay(TimeSpan.FromMilliseconds(250), delayCancellation.Token);
        var winner = await Task.WhenAny(second, delay).ConfigureAwait(false);
        delayCancellation.Cancel();
        winner.Should().NotBeSameAs(second);

        releaseStep.SetResult();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);

        setup.Mediator.SentCommands.Should().Equal("first", "second", "complete");
        setup.Orchestrator.CompleteCalls.Should().Be(1);
    }

    /// <summary>
    ///     Builds one correlation in the test saga definition.
    /// </summary>
    /// <param name="workspaceId">The workspace business key.</param>
    /// <returns>The saga correlation.</returns>
    private static SagaCorrelation CreateCorrelation(string workspaceId)
    {
        return new SagaCorrelation
        {
            CorrelationId = workspaceId,
            SagaDefinitionId = "test-saga"
        };
    }

    /// <summary>
    ///     Creates the orchestrator, store, scheduler, mediator, and runner for one test case.
    /// </summary>
    /// <returns>The test setup.</returns>
    private static TestSetup CreateSetup()
    {
        var serializer = new SystemTextJsonMessageSerializer();
        var store = new InMemorySagaStore(serializer);
        var scheduler = new RecordingScheduler();
        var mediator = new RecordingMediator();
        var orchestrator = new ScriptedOrchestrator();
        var runner = new SagaOrchestratorRunner<TestState, TestTrigger>(
            orchestrator,
            store,
            scheduler,
            mediator);

        return new TestSetup(runner, orchestrator, store, scheduler, mediator);
    }

    /// <summary>
    ///     The runner and its fakes for one test case.
    /// </summary>
    /// <param name="Runner">The runner under test.</param>
    /// <param name="Orchestrator">The scripted orchestrator.</param>
    /// <param name="Store">The in-memory saga store.</param>
    /// <param name="Scheduler">The recording scheduler.</param>
    /// <param name="Mediator">The recording mediator.</param>
    private sealed record TestSetup(
        SagaOrchestratorRunner<TestState, TestTrigger> Runner,
        ScriptedOrchestrator Orchestrator,
        InMemorySagaStore Store,
        RecordingScheduler Scheduler,
        RecordingMediator Mediator);

    /// <summary>
    ///     Orchestrator state tracked for one test workflow.
    /// </summary>
    private sealed class TestState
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
    ///     Message that starts the test workflow.
    /// </summary>
    private sealed class TestTrigger
    {
        /// <summary>
        ///     Gets or sets the workspace business key.
        /// </summary>
        public string WorkspaceId { get; set; } = string.Empty;
    }

    /// <summary>
    ///     Participant command sent by workflow steps.
    /// </summary>
    private sealed class ParticipantCommand : ICommand
    {
        /// <summary>
        ///     Gets or sets the step key that sent the command.
        /// </summary>
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>
    ///     Orchestrator with scripted per-step outcomes.
    /// </summary>
    private sealed class ScriptedOrchestrator : ISagaOrchestrator<TestState, TestTrigger>
    {
        /// <summary>
        ///     Gets the scripted outcomes queued per step key.
        /// </summary>
        public Dictionary<string, Queue<Func<StepOutcome>>> Scripts { get; } = new(StringComparer.Ordinal);

        /// <summary>
        ///     Gets or sets the signal completed when the first step is entered in the concurrency test.
        /// </summary>
        private TaskCompletionSource? _stepEntered;

        /// <summary>
        ///     Gets or sets the gate the first step awaits in the concurrency test.
        /// </summary>
        private TaskCompletionSource? _releaseStep;

        /// <summary>
        ///     Gets the number of times the completion ran.
        /// </summary>
        public int CompleteCalls { get; private set; }

        /// <inheritdoc />
        public string SagaDefinitionId => "test-saga";

        /// <inheritdoc />
        public string CorrelationKey(TestTrigger trigger)
        {
            return trigger.WorkspaceId;
        }

        /// <inheritdoc />
        public TestState CreateInitialState(TestTrigger trigger)
        {
            return new TestState { WorkspaceId = trigger.WorkspaceId };
        }

        /// <inheritdoc />
        public IReadOnlyList<SagaStep<TestState>> Steps =>
        [
            new("first", RunFirstAsync, []),
            new("second", RunSecondAsync, [])
        ];

        /// <inheritdoc />
        public Task CompleteAsync(TestState state, ICommandMediator commands, CancellationToken cancellationToken)
        {
            CompleteCalls++;
            return commands.SendAsync(new ParticipantCommand { Name = "complete" }, null, cancellationToken);
        }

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
        ///     Blocks the first step until the test releases it, for the concurrency test.
        /// </summary>
        /// <param name="stepEntered">The signal completed when the first step is entered.</param>
        /// <param name="releaseStep">The gate the first step awaits.</param>
        public void BlockFirstStep(TaskCompletionSource stepEntered, TaskCompletionSource releaseStep)
        {
            _stepEntered = stepEntered;
            _releaseStep = releaseStep;
        }

        /// <summary>
        ///     Runs the first step, blocking on the test gate when one is set.
        /// </summary>
        /// <param name="state">The orchestrator state mutated in place by the step.</param>
        /// <param name="commands">The command mediator used to send the participant command.</param>
        /// <param name="cancellationToken">A token that cancels the operation.</param>
        /// <returns>The scripted outcome, or completed when the step has no script left.</returns>
        private async Task<StepOutcome> RunFirstAsync(
            TestState state,
            ICommandMediator commands,
            CancellationToken cancellationToken)
        {
            await commands.SendAsync(new ParticipantCommand { Name = "first" }, null, cancellationToken)
                .ConfigureAwait(false);
            state.Notes.Add("first");

            if (_stepEntered is not null && _releaseStep is not null)
            {
                _stepEntered.TrySetResult();
                await _releaseStep.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return NextOutcome("first");
        }

        /// <summary>
        ///     Runs the second step.
        /// </summary>
        /// <param name="state">The orchestrator state mutated in place by the step.</param>
        /// <param name="commands">The command mediator used to send the participant command.</param>
        /// <param name="cancellationToken">A token that cancels the operation.</param>
        /// <returns>The scripted outcome, or completed when the step has no script left.</returns>
        private async Task<StepOutcome> RunSecondAsync(
            TestState state,
            ICommandMediator commands,
            CancellationToken cancellationToken)
        {
            await commands.SendAsync(new ParticipantCommand { Name = "second" }, null, cancellationToken)
                .ConfigureAwait(false);
            state.Notes.Add("second");

            return NextOutcome("second");
        }

        /// <summary>
        ///     Returns the next scripted outcome for one step key, or completed when no script remains.
        /// </summary>
        /// <param name="key">The stable step key.</param>
        /// <returns>The outcome for this attempt.</returns>
        private StepOutcome NextOutcome(string key)
        {
            return Scripts.TryGetValue(key, out var script) && script.Count > 0
                ? script.Dequeue()()
                : new StepOutcome.Completed();
        }
    }

    /// <summary>
    ///     Command mediator that records sent commands with their stamped identity and cause.
    /// </summary>
    private sealed class RecordingMediator : ICommandMediator
    {
        /// <summary>
        ///     Gets the step keys sent through the mediator, in send order.
        /// </summary>
        public List<string> SentCommands { get; } = [];

        /// <summary>
        ///     Gets the recorded sends with their stamped tenant and cause, in send order.
        /// </summary>
        public List<RecordedSend> Sends { get; } = [];

        /// <inheritdoc />
        public Task SendAsync(
            ICommand command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            var name = command is ParticipantCommand participant ? participant.Name : command.GetType().Name;
            SentCommands.Add(name);
            Sends.Add(new RecordedSend(
                name,
                commandMediationSettings?.Identity?.TenantId,
                commandMediationSettings?.Cause));
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task<TCommandResult> SendAsync<TCommandResult>(
            ICommand<TCommandResult> command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("These tests only send commands without results.");
        }

        /// <inheritdoc />
        public Task<MediationResult> TrySendAsync(
            ICommand command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("These tests only send commands without results.");
        }

        /// <inheritdoc />
        public Task<MediationResult<TCommandResult>> TrySendAsync<TCommandResult>(
            ICommand<TCommandResult> command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("These tests only send commands without results.");
        }

        /// <inheritdoc />
        public Task<MediationDecision> EvaluateAsync(
            ICommand command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("These tests only send commands without results.");
        }

        /// <summary>
        ///     One recorded command send with the identity and cause it carried.
        /// </summary>
        /// <param name="Name">The step key that sent the command.</param>
        /// <param name="TenantId">The tenant on the send settings identity.</param>
        /// <param name="Cause">The cause on the send settings.</param>
        public sealed record RecordedSend(string Name, string? TenantId, MediationCause? Cause);
    }

    /// <summary>
    ///     Scheduler that records scheduled and cancelled wakeups.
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
}
