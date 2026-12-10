using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Orchestration;

namespace LiteBus.Storage.UnitTests.Saga;

/// <summary>
///     Verifies one orchestrator pass through failed, held, resumed and completed records each saga counter once with
///     its span.
/// </summary>
public sealed class SagaOrchestratorTelemetryTests
{
    /// <summary>
    ///     The correlation identifier observed by the telemetry test.
    /// </summary>
    private const string CorrelationId = "ws-telemetry-1";

    /// <summary>
    ///     Verifies a failing step records held without the terminal faulted counter, and the resumed pass records step completion and completion.
    /// </summary>
    [Fact]
    public async Task RunPass_WhenStepFailsThenCompletesOnResume_RecordsEachCounterOnceWithSpans()
    {
        var measurements = new List<RecordedMeasurement>();
        using var meterListener = ListenToSagaMeter(measurements);
        var activities = new List<RecordedActivity>();
        using var activityListener = ListenToSagaSource(activities);

        var serializer = new SystemTextJsonMessageSerializer();
        var store = new InMemorySagaStore(serializer);
        var scheduler = new RecordingScheduler();
        var mediator = new RecordingMediator();
        var orchestrator = new TelemetryOrchestrator();
        var runner = new SagaOrchestratorRunner<TelemetryState, TelemetryTrigger>(
            orchestrator,
            store,
            scheduler,
            mediator);

        await runner.RunTriggerAsync(new TelemetryTrigger { WorkspaceId = CorrelationId }, null).ConfigureAwait(false);

        var wakeup = scheduler.Scheduled.Should().ContainSingle().Subject;
        wakeup.Message.Should().Be(new SagaOrchestratorWakeup("telemetry-saga", CorrelationId));

        await runner.ResumeAsync((SagaOrchestratorWakeup) wakeup.Message, null).ConfigureAwait(false);

        MeasurementsFor(measurements, "litebus.saga.started").Should().ContainSingle()
            .Which.Tags.Should().NotContainKey("litebus.saga.correlation");
        MeasurementsFor(measurements, "litebus.saga.step.completed").Should().ContainSingle()
            .Which.Tags.Should().Contain("litebus.saga.step", "only");
        MeasurementsFor(measurements, "litebus.saga.held").Should().ContainSingle()
            .Which.Tags.Should().Contain("litebus.saga.reason", "boom");
        MeasurementsFor(measurements, "litebus.saga.faulted").Should().BeEmpty();
        MeasurementsFor(measurements, "litebus.saga.completed").Should().ContainSingle();

        var sagaSpans = activities.Where(activity => activity.Name == "saga").ToList();
        sagaSpans.Should().HaveCount(2);
        sagaSpans.Should().OnlyContain(activity => activity.Tags.GetValueOrDefault("litebus.saga.correlation") == CorrelationId);

        var stepSpans = activities.Where(activity => activity.Name == "saga.step").ToList();
        stepSpans.Should().HaveCount(2);
        stepSpans.Should().OnlyContain(activity => activity.Tags.GetValueOrDefault("litebus.saga.step") == "only");
    }

    /// <summary>
    ///     Collects the measurements one instrument emits for the telemetry saga definition.
    /// </summary>
    /// <param name="measurements">The observed measurements.</param>
    /// <param name="instrumentName">The instrument name to collect.</param>
    /// <returns>The observed measurements for the instrument and the telemetry definition.</returns>
    private static List<RecordedMeasurement> MeasurementsFor(List<RecordedMeasurement> measurements, string instrumentName)
    {
        return measurements
            .Where(measurement =>
                measurement.InstrumentName == instrumentName &&
                measurement.Tags.GetValueOrDefault("litebus.saga.definition") as string == "telemetry-saga")
            .ToList();
    }

    /// <summary>
    ///     Listens to the saga meter with full measurement capture.
    /// </summary>
    /// <param name="measurements">The observed measurements.</param>
    /// <returns>The registered meter listener.</returns>
    private static MeterListener ListenToSagaMeter(List<RecordedMeasurement> measurements)
    {
        var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, measurementListener) =>
        {
            if (instrument.Meter.Name == "LiteBus.Saga")
            {
                measurementListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            var copied = new Dictionary<string, object?>();

            foreach (var tag in tags.ToArray())
            {
                copied[tag.Key] = tag.Value;
            }

            measurements.Add(new RecordedMeasurement(instrument.Name, value, copied));
        });
        listener.Start();

        return listener;
    }

    /// <summary>
    ///     Listens to the saga activity source with full sampling.
    /// </summary>
    /// <param name="activities">The stopped activities.</param>
    /// <returns>The registered activity listener.</returns>
    private static ActivityListener ListenToSagaSource(List<RecordedActivity> activities)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "LiteBus.Saga",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData
        };

        listener.ActivityStopped += activity =>
        {
            var copied = new Dictionary<string, string?>();

            foreach (var tag in activity.Tags)
            {
                copied[tag.Key] = tag.Value;
            }

            activities.Add(new RecordedActivity(activity.OperationName, copied));
        };

        ActivitySource.AddActivityListener(listener);

        return listener;
    }

    /// <summary>
    ///     Orchestrator state tracked for one telemetry workflow in telemetry tests.
    /// </summary>
    private sealed class TelemetryState
    {
        /// <summary>
        ///     Gets or sets the workspace business key.
        /// </summary>
        public string? WorkspaceId { get; set; }

        /// <summary>
        ///     Gets or sets how many times the only step ran, so the first pass fails and the resumed pass completes.
        /// </summary>
        public int Attempts { get; set; }
    }

    /// <summary>
    ///     Message that starts the telemetry workflow.
    /// </summary>
    private sealed class TelemetryTrigger
    {
        /// <summary>
        ///     Gets or sets the workspace business key.
        /// </summary>
        public string WorkspaceId { get; set; } = string.Empty;
    }

    /// <summary>
    ///     Participant command sent by workflow steps in telemetry tests.
    /// </summary>
    private sealed class TelemetryCommand : ICommand;

    /// <summary>
    ///     Step orchestrator with one step that throws on its first attempt and completes on resume.
    /// </summary>
    private sealed class TelemetryOrchestrator : ISagaOrchestrator<TelemetryState, TelemetryTrigger>
    {
        /// <inheritdoc />
        public string SagaDefinitionId => "telemetry-saga";

        /// <inheritdoc />
        public string CorrelationKey(TelemetryTrigger trigger)
        {
            return trigger.WorkspaceId;
        }

        /// <inheritdoc />
        public TelemetryState CreateInitialState(TelemetryTrigger trigger)
        {
            return new TelemetryState { WorkspaceId = trigger.WorkspaceId };
        }

        /// <inheritdoc />
        public IReadOnlyList<SagaStep<TelemetryState>> Steps =>
        [
            new("only", RunOnlyAsync, [])
        ];

        /// <inheritdoc />
        public Task CompleteAsync(TelemetryState state, ICommandMediator commands, CancellationToken cancellationToken)
        {
            return commands.SendAsync(new TelemetryCommand(), null, cancellationToken);
        }

        /// <summary>
        ///     Runs the only step: it throws on the first attempt and completes on resume.
        /// </summary>
        /// <param name="state">The orchestrator state mutated in place by the step.</param>
        /// <param name="commands">The command mediator used to send the participant command.</param>
        /// <param name="cancellationToken">A token that cancels the operation.</param>
        /// <returns>The failed outcome on the first attempt, or the completed outcome on resume.</returns>
        private static async Task<StepOutcome> RunOnlyAsync(
            TelemetryState state,
            ICommandMediator commands,
            CancellationToken cancellationToken)
        {
            await commands.SendAsync(new TelemetryCommand(), null, cancellationToken).ConfigureAwait(false);
            state.Attempts++;

            if (state.Attempts == 1)
            {
                throw new InvalidOperationException("boom");
            }

            return new StepOutcome.Completed();
        }
    }

    /// <summary>
    ///     Command mediator that records sent participant commands for telemetry tests.
    /// </summary>
    private sealed class RecordingMediator : ICommandMediator
    {
        /// <summary>
        ///     Gets the commands sent through the mediator, in send order.
        /// </summary>
        public List<string> SentCommands { get; } = [];

        /// <inheritdoc />
        public Task SendAsync(ICommand command, CommandMediationSettings? commandMediationSettings = null, CancellationToken cancellationToken = default)
        {
            SentCommands.Add(command.GetType().Name);
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task<TCommandResult> SendAsync<TCommandResult>(
            ICommand<TCommandResult> command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("Telemetry tests only send commands without results.");
        }

        /// <inheritdoc />
        public Task<MediationResult> TrySendAsync(
            ICommand command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("Telemetry tests only send commands without results.");
        }

        /// <inheritdoc />
        public Task<MediationResult<TCommandResult>> TrySendAsync<TCommandResult>(
            ICommand<TCommandResult> command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("Telemetry tests only send commands without results.");
        }

        /// <inheritdoc />
        public Task<MediationDecision> EvaluateAsync(
            ICommand command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("Telemetry tests only send commands without results.");
        }
    }

    /// <summary>
    ///     Scheduler that records scheduled and cancelled wakeups for telemetry tests.
    /// </summary>
    private sealed class RecordingScheduler : ISagaScheduler
    {
        /// <summary>
        ///     Gets the scheduled wakeups in schedule order.
        /// </summary>
        public List<ScheduledWakeup> Scheduled { get; } = [];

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
    ///     One observed counter measurement with its tags.
    /// </summary>
    /// <param name="InstrumentName">The instrument that emitted the measurement.</param>
    /// <param name="Value">The recorded value.</param>
    /// <param name="Tags">The tag values keyed by tag name.</param>
    private sealed record RecordedMeasurement(
        string InstrumentName,
        long Value,
        Dictionary<string, object?> Tags);

    /// <summary>
    ///     One stopped activity with its tags.
    /// </summary>
    /// <param name="Name">The operation name of the stopped activity.</param>
    /// <param name="Tags">The tag values keyed by tag name.</param>
    private sealed record RecordedActivity(
        string Name,
        Dictionary<string, string?> Tags);
}
