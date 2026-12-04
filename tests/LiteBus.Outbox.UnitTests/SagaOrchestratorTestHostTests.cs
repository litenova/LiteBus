using LiteBus.Commands.Abstractions;
using LiteBus.Saga.Abstractions;
using LiteBus.Testing;

namespace LiteBus.Outbox.UnitTests;

/// <summary>
///     Verifies the in-memory saga orchestrator test host runs orchestrations with a fake clock, advances seven-day
///     holds without real waits, and resumes after a simulated crash.
/// </summary>
public sealed class SagaOrchestratorTestHostTests
{
    /// <summary>
    ///     Verifies a step held for seven days stays held after six days and completes after the seventh.
    /// </summary>
    [Fact]
    public async Task HoldSevenDays_AdvanceCompletesWithoutRealWaits()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var orchestrator = new ScriptedOrchestrator();
        var host = new SagaOrchestratorTestHost<ErasureState, ErasureTrigger>(orchestrator, clock);
        orchestrator.Script("vat", () => new StepOutcome.Held("retention-hold", TimeSpan.FromDays(7)));

        await host.StartAsync(new ErasureTrigger { WorkspaceId = "ws-7day" }).ConfigureAwait(false);

        var held = await host.LoadAsync("ws-7day").ConfigureAwait(false);
        held.Should().NotBeNull();
        held!.Status.Should().Be(SagaStatus.Held);
        held.StatusReason.Should().Be("retention-hold");
        held.IsCompleted.Should().BeFalse();
        host.PendingWakeups.Should().ContainSingle();
        host.PendingWakeups[0].Should().Be(new SagaOrchestratorWakeup(orchestrator.SagaDefinitionId, "ws-7day"));
        Names(host.SentCommands).Should().Equal("books", "vat");

        await host.AdvanceAsync(TimeSpan.FromDays(6)).ConfigureAwait(false);

        var stillHeld = await host.LoadAsync("ws-7day").ConfigureAwait(false);
        stillHeld.Should().NotBeNull();
        stillHeld!.IsCompleted.Should().BeFalse();
        stillHeld.Status.Should().Be(SagaStatus.Held);
        Names(host.SentCommands).Should().Equal("books", "vat");

        await host.AdvanceAsync(TimeSpan.FromDays(1)).ConfigureAwait(false);

        var completed = await host.LoadAsync("ws-7day").ConfigureAwait(false);
        completed.Should().NotBeNull();
        completed!.IsCompleted.Should().BeTrue();
        completed.Status.Should().Be(SagaStatus.Completed);
        host.PendingWakeups.Should().BeEmpty();
        Names(host.SentCommands).Should().Equal("books", "vat", "vat", "complete");
        orchestrator.CompleteCalls.Should().Be(1);
    }

    /// <summary>
    ///     Verifies a crash after one step resumes by skipping the steps that already completed.
    /// </summary>
    [Fact]
    public async Task CrashAfterStep_ResumesSkippingCompletedSteps()
    {
        var orchestrator = new ScriptedOrchestrator();
        orchestrator.Definitions.Clear();
        orchestrator.Definitions.Add(new StepDefinition("a", []));
        orchestrator.Definitions.Add(new StepDefinition("b", []));
        orchestrator.Definitions.Add(new StepDefinition("c", []));
        orchestrator.Definitions.Add(new StepDefinition("d", []));
        var host = new SagaOrchestratorTestHost<ErasureState, ErasureTrigger>(orchestrator);
        host.CrashAfterStep("b");

        await host.StartAsync(new ErasureTrigger { WorkspaceId = "ws-crash" }).ConfigureAwait(false);

        var crashed = await host.LoadAsync("ws-crash").ConfigureAwait(false);
        crashed.Should().NotBeNull();
        crashed!.IsCompleted.Should().BeFalse();
        crashed.Status.Should().Be(SagaStatus.Running);
        crashed.State.Steps.Should().HaveCount(4);
        crashed.State.Steps.Should().Contain(record => record.Key == "a" && record.Status == SagaStepStatus.Completed);
        crashed.State.Steps.Should().Contain(record => record.Key == "b" && record.Status == SagaStepStatus.Completed);
        crashed.State.Steps.Should().Contain(record => record.Key == "c" && record.Status == SagaStepStatus.Pending);
        Names(host.SentCommands).Should().Equal("a", "b");
        host.PendingWakeups.Should().BeEmpty();

        await host.ResumeAsync("ws-crash").ConfigureAwait(false);

        var completed = await host.LoadAsync("ws-crash").ConfigureAwait(false);
        completed.Should().NotBeNull();
        completed!.IsCompleted.Should().BeTrue();
        Names(host.SentCommands).Should().Equal("a", "b", "c", "d", "complete");
        orchestrator.CompleteCalls.Should().Be(1);
    }

    /// <summary>
    ///     Verifies a trigger with a blank business key is rejected before any command is sent.
    /// </summary>
    [Fact]
    public async Task Start_WhenCorrelationKeyIsBlank_Throws()
    {
        var orchestrator = new ScriptedOrchestrator();
        var host = new SagaOrchestratorTestHost<ErasureState, ErasureTrigger>(orchestrator);

        var action = () => host.StartAsync(new ErasureTrigger { WorkspaceId = " " });

        await action.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
        host.SentCommands.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies advancing the fake clock by a negative duration is rejected.
    /// </summary>
    [Fact]
    public async Task Advance_WhenDelayIsNegative_Throws()
    {
        var orchestrator = new ScriptedOrchestrator();
        var host = new SagaOrchestratorTestHost<ErasureState, ErasureTrigger>(orchestrator);

        var action = () => host.AdvanceAsync(TimeSpan.FromMinutes(-1));

        await action.Should().ThrowAsync<ArgumentOutOfRangeException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies arming a crash for an unknown step key is rejected.
    /// </summary>
    [Fact]
    public void CrashAfterStep_WhenKeyIsUnknown_Throws()
    {
        var orchestrator = new ScriptedOrchestrator();
        var host = new SagaOrchestratorTestHost<ErasureState, ErasureTrigger>(orchestrator);

        var action = () => host.CrashAfterStep("ghost");

        action.Should().Throw<ArgumentException>();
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
    ///     Orchestrator state tracked for test-host workflows.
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
    ///     Participant command sent by workflow steps in test-host tests.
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
    ///     Orchestrator with scripted per-step outcomes for test-host tests.
    /// </summary>
    private sealed class ScriptedOrchestrator : ISagaOrchestrator<ErasureState, ErasureTrigger>
    {
        /// <summary>
        ///     Gets the step definitions in registration order.
        /// </summary>
        public List<StepDefinition> Definitions { get; } =
        [
            new("books", []),
            new("vat", [])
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
        public string SagaDefinitionId => "test-erasure";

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
}
