namespace LiteBus.Saga;

/// <summary>
///     Names the activity source, meter, instruments and attributes the saga lifecycle records, so an exporter can
///     subscribe to them by constant.
/// </summary>
/// <remarks>
///     These names are part of the consumer contract: renaming or removing one is a breaking change. Register the
///     meter with <c>AddLiteBusSagaMetrics()</c> from <c>LiteBus.Saga.Extensions.OpenTelemetry</c>, or with
///     <c>AddMeter(LiteBusSagaTelemetry.MeterName)</c> on any meter provider.
/// </remarks>
public static class LiteBusSagaTelemetry
{
    /// <summary>
    ///     Gets the activity source name used for saga lifecycle spans.
    /// </summary>
    public const string ActivitySourceName = "LiteBus.Saga";

    /// <summary>
    ///     Gets the meter name used for saga lifecycle metrics.
    /// </summary>
    public const string MeterName = "LiteBus.Saga";

    /// <summary>
    ///     Gets the instrument name incremented when a saga instance starts.
    /// </summary>
    public const string StartedInstrumentName = "litebus.saga.started";

    /// <summary>
    ///     Gets the instrument name incremented when a saga orchestration step completes.
    /// </summary>
    public const string StepCompletedInstrumentName = "litebus.saga.step.completed";

    /// <summary>
    ///     Gets the instrument name incremented when a saga instance is held for a later wakeup.
    /// </summary>
    public const string HeldInstrumentName = "litebus.saga.held";

    /// <summary>
    ///     Gets the instrument name incremented when a saga instance completes.
    /// </summary>
    public const string CompletedInstrumentName = "litebus.saga.completed";

    /// <summary>
    ///     Gets the instrument name incremented when a saga instance ends with a failure.
    /// </summary>
    public const string FaultedInstrumentName = "litebus.saga.faulted";

    /// <summary>
    ///     Gets the OpenTelemetry attribute key carrying the saga definition identifier.
    /// </summary>
    public const string SagaDefinitionAttributeName = "litebus.saga.definition";

    /// <summary>
    ///     Gets the OpenTelemetry attribute key carrying the saga correlation identifier.
    /// </summary>
    public const string CorrelationIdAttributeName = "litebus.saga.correlation";

    /// <summary>
    ///     Gets the OpenTelemetry attribute key carrying the orchestration step key.
    /// </summary>
    public const string StepKeyAttributeName = "litebus.saga.step";

    /// <summary>
    ///     Gets the OpenTelemetry attribute key carrying the held or fault reason.
    /// </summary>
    public const string ReasonAttributeName = "litebus.saga.reason";
}
