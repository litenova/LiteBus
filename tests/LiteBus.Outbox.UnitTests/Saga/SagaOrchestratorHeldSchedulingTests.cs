using LiteBus.Commands.Abstractions;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Saga;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Orchestration;

namespace LiteBus.Outbox.UnitTests.Saga;

/// <summary>
///     Verifies that a held orchestrator pass schedules its wakeup before it persists the held status, so a
///     scheduling failure never strands the saga held with no wakeup.
/// </summary>
public sealed class SagaOrchestratorHeldSchedulingTests
{
    /// <summary>
    ///     The saga definition identifier owned by the held orchestrator.
    /// </summary>
    private const string SagaDefinitionId = "held-scheduling";

    /// <summary>
    ///     Verifies that a scheduling failure leaves the persisted saga running instead of held.
    /// </summary>
    [Fact]
    public async Task RunTrigger_WhenSchedulingFails_ShouldNotPersistHeldStatus()
    {
        var store = new InMemorySagaStore(new SystemTextJsonMessageSerializer());
        var scheduler = new HeldScheduler(store) { ThrowOnSchedule = true };
        var runner = new SagaOrchestratorRunner<HeldState, HeldTrigger>(
            new HeldOrchestrator(),
            store,
            scheduler,
            new RecordingMediator());

        var act = () => runner.RunTriggerAsync(new HeldTrigger("ws-failed"), null);

        await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

        var loaded = await store.LoadAsync<SagaOrchestration<HeldState>>(
                HeldCorrelation("ws-failed"),
                CancellationToken.None)
            .ConfigureAwait(false);

        loaded.Should().NotBeNull();
        loaded!.Status.Should().Be(SagaStatus.Running);
        scheduler.StatusWhenScheduled.Should().Be(SagaStatus.Running);
    }

    /// <summary>
    ///     Verifies that the wakeup is scheduled while the saga still reads running, and the held status lands after.
    /// </summary>
    [Fact]
    public async Task RunTrigger_WhenStepHeld_ShouldScheduleBeforePersistingHeldStatus()
    {
        var store = new InMemorySagaStore(new SystemTextJsonMessageSerializer());
        var scheduler = new HeldScheduler(store);
        var runner = new SagaOrchestratorRunner<HeldState, HeldTrigger>(
            new HeldOrchestrator(),
            store,
            scheduler,
            new RecordingMediator());

        await runner.RunTriggerAsync(new HeldTrigger("ws-held"), null).ConfigureAwait(false);

        scheduler.StatusWhenScheduled.Should().Be(SagaStatus.Running);

        var loaded = await store.LoadAsync<SagaOrchestration<HeldState>>(
                HeldCorrelation("ws-held"),
                CancellationToken.None)
            .ConfigureAwait(false);

        loaded.Should().NotBeNull();
        loaded!.Status.Should().Be(SagaStatus.Held);
        loaded.StatusReason.Should().Be("retention-hold");
    }

    /// <summary>
    ///     Builds the correlation for one workspace in the held saga definition.
    /// </summary>
    /// <param name="workspaceId">The workspace business key.</param>
    /// <returns>The saga correlation for the held saga definition.</returns>
    private static SagaCorrelation HeldCorrelation(string workspaceId)
    {
        return new SagaCorrelation
        {
            CorrelationId = workspaceId,
            SagaDefinitionId = SagaDefinitionId
        };
    }

    /// <summary>
    ///     Orchestrator state tracked for one held workflow.
    /// </summary>
    private sealed class HeldState
    {
        /// <summary>
        ///     Gets or sets the workspace business key.
        /// </summary>
        public string WorkspaceId { get; set; } = string.Empty;
    }

    /// <summary>
    ///     Trigger that starts the held workflow.
    /// </summary>
    /// <param name="WorkspaceId">The workspace business key.</param>
    private sealed record HeldTrigger(string WorkspaceId);

    /// <summary>
    ///     Orchestrator whose only step holds on its first pass.
    /// </summary>
    private sealed class HeldOrchestrator : ISagaOrchestrator<HeldState, HeldTrigger>
    {
        /// <inheritdoc />
        public string SagaDefinitionId => SagaOrchestratorHeldSchedulingTests.SagaDefinitionId;

        /// <inheritdoc />
        public string CorrelationKey(HeldTrigger trigger)
        {
            return trigger.WorkspaceId;
        }

        /// <inheritdoc />
        public HeldState CreateInitialState(HeldTrigger trigger)
        {
            return new HeldState { WorkspaceId = trigger.WorkspaceId };
        }

        /// <inheritdoc />
        public IReadOnlyList<SagaStep<HeldState>> Steps =>
        [
            new(
                "hold",
                static (state, commands, cancellationToken) =>
                    Task.FromResult<StepOutcome>(new StepOutcome.Held("retention-hold", TimeSpan.FromMinutes(30))),
                [])
        ];

        /// <inheritdoc />
        public Task CompleteAsync(HeldState state, ICommandMediator commands, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     Scheduler that records the persisted saga status at schedule time and can fail the schedule.
    /// </summary>
    private sealed class HeldScheduler : ISagaScheduler
    {
        /// <summary>
        ///     The saga store read at schedule time.
        /// </summary>
        private readonly ISagaStore _store;

        /// <summary>
        ///     Initializes a new instance of the <see cref="HeldScheduler" /> class.
        /// </summary>
        /// <param name="store">The saga store read at schedule time.</param>
        public HeldScheduler(ISagaStore store)
        {
            _store = store;
        }

        /// <summary>
        ///     Gets or sets a value indicating whether scheduling throws instead of recording the wakeup.
        /// </summary>
        public bool ThrowOnSchedule { get; init; }

        /// <summary>
        ///     Gets the persisted saga status observed when the wakeup was scheduled.
        /// </summary>
        public SagaStatus? StatusWhenScheduled { get; private set; }

        /// <inheritdoc />
        public async Task ScheduleAfterAsync<TMessage>(
            TMessage message,
            TimeSpan delay,
            string key,
            CancellationToken cancellationToken = default)
            where TMessage : notnull
        {
            if (message is SagaOrchestratorWakeup wakeup)
            {
                var loaded = await _store.LoadAsync<SagaOrchestration<HeldState>>(
                        new SagaCorrelation
                        {
                            CorrelationId = wakeup.CorrelationKey,
                            SagaDefinitionId = wakeup.SagaDefinitionId
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
                StatusWhenScheduled = loaded?.Status;
            }

            if (ThrowOnSchedule)
            {
                throw new InvalidOperationException("Scheduling failed.");
            }
        }

        /// <inheritdoc />
        public Task CancelScheduledAsync(string key, CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     Command mediator that records nothing, because the held step sends no participant command.
    /// </summary>
    private sealed class RecordingMediator : ICommandMediator
    {
        /// <inheritdoc />
        public Task SendAsync(ICommand command, CommandMediationSettings? commandMediationSettings = null, CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task<TCommandResult> SendAsync<TCommandResult>(
            ICommand<TCommandResult> command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("Held scheduling tests only send commands without results.");
        }

        /// <inheritdoc />
        public Task<MediationResult> TrySendAsync(
            ICommand command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("Held scheduling tests only send commands through SendAsync.");
        }

        /// <inheritdoc />
        public Task<MediationResult<TCommandResult>> TrySendAsync<TCommandResult>(
            ICommand<TCommandResult> command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("Held scheduling tests only send commands through SendAsync.");
        }

        /// <inheritdoc />
        public Task<MediationDecision> EvaluateAsync(
            ICommand command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("Held scheduling tests do not evaluate commands.");
        }
    }
}
