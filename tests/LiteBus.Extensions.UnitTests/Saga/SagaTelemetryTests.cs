using System.Diagnostics;
using System.Diagnostics.Metrics;
using LiteBus.Saga;

namespace LiteBus.Extensions.UnitTests.Saga;

/// <summary>
///     Verifies the saga lifecycle counters and spans record on the documented names with saga attributes.
/// </summary>
public sealed class SagaTelemetryTests
{
    /// <summary>
    ///     Verifies starting a saga records the started counter with the definition tag and without the high-cardinality correlation tag.
    /// </summary>
    [Fact]
    public void RecordStarted_ShouldEmitStartedCounterWithSagaTags()
    {
        var measurements = CollectMeasurements(() => SagaTelemetry.RecordStarted("erasure", "workspace-1"));

        measurements.Should().ContainSingle();
        measurements[0].InstrumentName.Should().Be("litebus.saga.started");
        measurements[0].Value.Should().Be(1);
        measurements[0].Tags.Should().Contain("litebus.saga.definition", "erasure");
        measurements[0].Tags.Should().NotContainKey("litebus.saga.correlation");
    }

    /// <summary>
    ///     Verifies completing a step records the step counter with the step key tag.
    /// </summary>
    [Fact]
    public void RecordStepCompleted_ShouldEmitStepCounterWithStepTag()
    {
        var measurements = CollectMeasurements(
            () => SagaTelemetry.RecordStepCompleted("erasure", "workspace-1", "books"));

        measurements.Should().ContainSingle();
        measurements[0].InstrumentName.Should().Be("litebus.saga.step.completed");
        measurements[0].Tags.Should().Contain("litebus.saga.step", "books");
    }

    /// <summary>
    ///     Verifies holding a saga records the held counter with the reason tag.
    /// </summary>
    [Fact]
    public void RecordHeld_ShouldEmitHeldCounterWithReasonTag()
    {
        var measurements = CollectMeasurements(
            () => SagaTelemetry.RecordHeld("erasure", "workspace-1", "retention-hold"));

        measurements.Should().ContainSingle();
        measurements[0].InstrumentName.Should().Be("litebus.saga.held");
        measurements[0].Tags.Should().Contain("litebus.saga.reason", "retention-hold");
    }

    /// <summary>
    ///     Verifies completing a saga records the completed counter.
    /// </summary>
    [Fact]
    public void RecordCompleted_ShouldEmitCompletedCounter()
    {
        var measurements = CollectMeasurements(() => SagaTelemetry.RecordCompleted("erasure", "workspace-1"));

        measurements.Should().ContainSingle();
        measurements[0].InstrumentName.Should().Be("litebus.saga.completed");
        measurements[0].Value.Should().Be(1);
    }

    /// <summary>
    ///     Verifies faulting a saga records the faulted counter with the reason tag.
    /// </summary>
    [Fact]
    public void RecordFaulted_ShouldEmitFaultedCounterWithReasonTag()
    {
        var measurements = CollectMeasurements(
            () => SagaTelemetry.RecordFaulted("erasure", "workspace-1", "step-failed"));

        measurements.Should().ContainSingle();
        measurements[0].InstrumentName.Should().Be("litebus.saga.faulted");
        measurements[0].Tags.Should().Contain("litebus.saga.reason", "step-failed");
    }

    /// <summary>
    ///     Verifies a saga span carries the definition and correlation tags on the saga source.
    /// </summary>
    [Fact]
    public void StartSagaActivity_WhenListened_ShouldCarrySagaTags()
    {
        using var listener = ListenToSagaSource();
        using var activity = SagaTelemetry.StartSagaActivity("erasure", "workspace-1");

        activity.Should().NotBeNull();
        activity!.Source.Name.Should().Be("LiteBus.Saga");
        TagsOf(activity).Should().Contain("litebus.saga.definition", "erasure");
        TagsOf(activity).Should().Contain("litebus.saga.correlation", "workspace-1");
    }

    /// <summary>
    ///     Verifies a step span carries the step key alongside the saga tags.
    /// </summary>
    [Fact]
    public void StartStepActivity_WhenListened_ShouldCarryStepTag()
    {
        using var listener = ListenToSagaSource();
        using var activity = SagaTelemetry.StartStepActivity("erasure", "workspace-1", "books");

        activity.Should().NotBeNull();
        TagsOf(activity!).Should().Contain("litebus.saga.step", "books");
    }

    /// <summary>
    ///     Verifies starting a saga with a missing identifier fails instead of emitting an untagged counter.
    /// </summary>
    /// <param name="sagaDefinitionId">The saga definition identifier.</param>
    /// <param name="correlationId">The correlation identifier.</param>
    [Theory]
    [InlineData(null, "workspace-1")]
    [InlineData("", "workspace-1")]
    [InlineData("erasure", null)]
    [InlineData("erasure", " ")]
    public void RecordStarted_WhenIdentifierMissing_ShouldThrow(string? sagaDefinitionId, string? correlationId)
    {
        var started = () => SagaTelemetry.RecordStarted(sagaDefinitionId!, correlationId!);

        started.Should().Throw<ArgumentException>();
    }

    /// <summary>
    ///     Verifies recording a step with a missing step key fails instead of emitting an untagged counter.
    /// </summary>
    /// <param name="stepKey">The orchestration step key.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void RecordStepCompleted_WhenStepKeyMissing_ShouldThrow(string? stepKey)
    {
        var step = () => SagaTelemetry.RecordStepCompleted("erasure", "workspace-1", stepKey!);

        step.Should().Throw<ArgumentException>();
    }

    /// <summary>
    ///     Verifies recording a hold with a missing reason fails instead of emitting an untagged counter.
    /// </summary>
    /// <param name="reason">The held reason.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void RecordHeld_WhenReasonMissing_ShouldThrow(string? reason)
    {
        var held = () => SagaTelemetry.RecordHeld("erasure", "workspace-1", reason!);

        held.Should().Throw<ArgumentException>();
    }

    /// <summary>
    ///     Records the counter measurements one action emits on the saga meter.
    /// </summary>
    /// <param name="action">The recording call to observe.</param>
    /// <returns>The observed measurements.</returns>
    private static List<RecordedMeasurement> CollectMeasurements(Action action)
    {
        var measurements = new List<RecordedMeasurement>();

        using var listener = new MeterListener();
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

        action();

        return measurements;
    }

    /// <summary>
    ///     Listens to the saga activity source with full sampling.
    /// </summary>
    /// <returns>The registered activity listener.</returns>
    private static ActivityListener ListenToSagaSource()
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "LiteBus.Saga",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData
        };

        ActivitySource.AddActivityListener(listener);

        return listener;
    }

    /// <summary>
    ///     Copies the tags of one activity into a dictionary.
    /// </summary>
    /// <param name="activity">The activity holding the tags.</param>
    /// <returns>The tag values keyed by tag name.</returns>
    private static Dictionary<string, string?> TagsOf(Activity activity)
    {
        var tags = new Dictionary<string, string?>();

        foreach (var tag in activity.Tags)
        {
            tags[tag.Key] = tag.Value;
        }

        return tags;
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
}
