using LiteBus.Commands.Abstractions;
using LiteBus.Saga.Abstractions;
using LiteBus.Testing;

namespace LiteBus.Outbox.UnitTests.Testing;

/// <summary>
///     Verifies a crash armed after a step fires only when that step completes, never when it holds, fails, or faults.
/// </summary>
[Collection("Sequential")]
public sealed class SagaOrchestratorCrashAfterNonCompletedStepTests : LiteBusTestBase
{
    /// <summary>
    ///     Verifies a held step does not arm the crash, the resumed pass runs the step again, and only its
    ///     completion arms the crash before orchestration completion.
    /// </summary>
    [Fact]
    public async Task CrashAfterStep_when_step_holds_should_not_arm_until_the_step_completes()
    {
        var orchestrator = new ScriptedOrchestrator();
        orchestrator.Script("vat", () => new StepOutcome.Held("retention-hold", TimeSpan.FromDays(1)));
        var host = new SagaOrchestratorTestHost<ErasureState, ErasureTrigger>(orchestrator);
        host.CrashAfterStep("vat");

        await host.StartAsync(new ErasureTrigger { WorkspaceId = "ws-held" }).ConfigureAwait(false);

        var held = await host.LoadAsync("ws-held").ConfigureAwait(false);
        held.Should().NotBeNull();
        held!.Status.Should().Be(SagaStatus.Held);
        host.PendingWakeups.Should().ContainSingle();
        Names(host.SentCommands).Should().Equal("books", "vat");

        await host.AdvanceAsync(TimeSpan.FromDays(1)).ConfigureAwait(false);

        var crashedAfterCompletion = await host.LoadAsync("ws-held").ConfigureAwait(false);
        crashedAfterCompletion.Should().NotBeNull();
        crashedAfterCompletion!.IsCompleted.Should().BeFalse();
        crashedAfterCompletion.State.Steps.Should().Contain(
            record => record.Key == "vat" && record.Status == SagaStepStatus.Completed);
        Names(host.SentCommands).Should().Equal("books", "vat", "vat");

        await host.ResumeAsync("ws-held").ConfigureAwait(false);

        var completed = await host.LoadAsync("ws-held").ConfigureAwait(false);
        completed.Should().NotBeNull();
        completed!.IsCompleted.Should().BeTrue();
        Names(host.SentCommands).Should().Equal("books", "vat", "vat", "complete");
    }

    /// <summary>
    ///     Verifies a failed step does not arm the crash and the scheduled retry runs the step again.
    /// </summary>
    [Fact]
    public async Task CrashAfterStep_when_step_fails_should_not_arm_until_the_step_completes()
    {
        var orchestrator = new ScriptedOrchestrator();
        orchestrator.Script(
            "vat",
            () => new StepOutcome.Failed(new InvalidOperationException("vat failed"), TimeSpan.FromHours(1)));
        var host = new SagaOrchestratorTestHost<ErasureState, ErasureTrigger>(orchestrator);
        host.CrashAfterStep("vat");

        await host.StartAsync(new ErasureTrigger { WorkspaceId = "ws-failed" }).ConfigureAwait(false);

        var held = await host.LoadAsync("ws-failed").ConfigureAwait(false);
        held.Should().NotBeNull();
        held!.Status.Should().Be(SagaStatus.Held);
        host.PendingWakeups.Should().ContainSingle();
        Names(host.SentCommands).Should().Equal("books", "vat");

        await host.AdvanceAsync(TimeSpan.FromHours(1)).ConfigureAwait(false);

        var crashedAfterCompletion = await host.LoadAsync("ws-failed").ConfigureAwait(false);
        crashedAfterCompletion.Should().NotBeNull();
        crashedAfterCompletion!.IsCompleted.Should().BeFalse();
        crashedAfterCompletion.State.Steps.Should().Contain(
            record => record.Key == "vat" && record.Status == SagaStepStatus.Completed);
        Names(host.SentCommands).Should().Equal("books", "vat", "vat");

        await host.ResumeAsync("ws-failed").ConfigureAwait(false);

        var completed = await host.LoadAsync("ws-failed").ConfigureAwait(false);
        completed.Should().NotBeNull();
        completed!.IsCompleted.Should().BeTrue();
        Names(host.SentCommands).Should().Equal("books", "vat", "vat", "complete");
    }

    /// <summary>
    ///     Verifies a faulted step does not arm the crash, ends the saga as faulted with its reason, schedules
    ///     no wakeup, and is not run again by a later resume.
    /// </summary>
    [Fact]
    public async Task CrashAfterStep_when_step_faults_should_not_arm_and_should_end_the_saga_as_faulted()
    {
        var orchestrator = new ScriptedOrchestrator();
        orchestrator.Script(
            "vat",
            () => new StepOutcome.Faulted(new InvalidOperationException("vat faulted"), "vat-faulted"));
        var host = new SagaOrchestratorTestHost<ErasureState, ErasureTrigger>(orchestrator);
        host.CrashAfterStep("vat");

        await host.StartAsync(new ErasureTrigger { WorkspaceId = "ws-faulted" }).ConfigureAwait(false);

        var faulted = await host.LoadAsync("ws-faulted").ConfigureAwait(false);
        faulted.Should().NotBeNull();
        faulted!.Status.Should().Be(SagaStatus.Faulted);
        faulted.StatusReason.Should().Be("vat-faulted");
        faulted.IsCompleted.Should().BeFalse();
        faulted.State.Steps.Should().Contain(
            record => record.Key == "vat" && record.Status == SagaStepStatus.Faulted && record.Reason == "vat-faulted");
        host.PendingWakeups.Should().BeEmpty();
        Names(host.SentCommands).Should().Equal("books", "vat");

        await host.ResumeAsync("ws-faulted").ConfigureAwait(false);

        var resumed = await host.LoadAsync("ws-faulted").ConfigureAwait(false);
        resumed.Should().NotBeNull();
        resumed!.Status.Should().Be(SagaStatus.Faulted);
        resumed.IsCompleted.Should().BeFalse();
        Names(host.SentCommands).Should().Equal("books", "vat");
    }

    /// <summary>
    ///     Gets the participant command names in send order.
    /// </summary>
    /// <param name="commands">The recorded commands.</param>
    /// <returns>The command names.</returns>
    private static IReadOnlyList<string> Names(IReadOnlyList<object> commands)
    {
        List<string> names = [];

        foreach (var command in commands)
        {
            if (command is ParticipantCommand participant)
            {
                names.Add(participant.Name);
            }
        }

        return names;
    }

    /// <summary>
    ///     Orchestrator state tracked for the crash-arming tests.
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
    ///     Message that starts the test-host workflow.
    /// </summary>
    private sealed class ErasureTrigger
    {
        /// <summary>
        ///     Gets or sets the workspace business key.
        /// </summary>
        public string WorkspaceId { get; set; } = string.Empty;
    }

    /// <summary>
    ///     Participant command sent by workflow steps in the crash-arming tests.
    /// </summary>
    private sealed class ParticipantCommand : ICommand
    {
        /// <summary>
        ///     Gets or sets the step key that sent the command.
        /// </summary>
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>
    ///     Orchestrator with scripted per-step outcomes for the crash-arming tests.
    /// </summary>
    private sealed class ScriptedOrchestrator : ISagaOrchestrator<ErasureState, ErasureTrigger>
    {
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

        /// <inheritdoc />
        public string SagaDefinitionId => "test-crash-arming";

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
            new SagaStep<ErasureState>(
                "books",
                (state, commands, cancellationToken) => RunStepAsync("books", state, commands, cancellationToken),
                []),
            new SagaStep<ErasureState>(
                "vat",
                (state, commands, cancellationToken) => RunStepAsync("vat", state, commands, cancellationToken),
                [])
        ];

        /// <inheritdoc />
        public Task CompleteAsync(ErasureState state, ICommandMediator commands, CancellationToken cancellationToken)
        {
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
}
