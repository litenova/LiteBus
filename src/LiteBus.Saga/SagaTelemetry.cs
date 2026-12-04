using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace LiteBus.Saga;

/// <summary>
///     Records saga lifecycle spans and counters on the <see cref="LiteBusSagaTelemetry.ActivitySourceName" />
///     source and the <see cref="LiteBusSagaTelemetry.MeterName" /> meter.
/// </summary>
internal static class SagaTelemetry
{
    /// <summary>
    ///     Gets the activity source used for saga lifecycle spans.
    /// </summary>
    public static readonly ActivitySource ActivitySource = new(LiteBusSagaTelemetry.ActivitySourceName);

    /// <summary>
    ///     Gets the meter used for saga lifecycle counters.
    /// </summary>
    private static readonly Meter Meter = new(LiteBusSagaTelemetry.MeterName);

    /// <summary>
    ///     Gets the counter incremented when a saga instance starts.
    /// </summary>
    private static readonly Counter<long> StartedCounter = Meter.CreateCounter<long>(
        LiteBusSagaTelemetry.StartedInstrumentName);

    /// <summary>
    ///     Gets the counter incremented when a saga orchestration step completes.
    /// </summary>
    private static readonly Counter<long> StepCompletedCounter = Meter.CreateCounter<long>(
        LiteBusSagaTelemetry.StepCompletedInstrumentName);

    /// <summary>
    ///     Gets the counter incremented when a saga instance is held for a later wakeup.
    /// </summary>
    private static readonly Counter<long> HeldCounter = Meter.CreateCounter<long>(
        LiteBusSagaTelemetry.HeldInstrumentName);

    /// <summary>
    ///     Gets the counter incremented when a saga instance completes.
    /// </summary>
    private static readonly Counter<long> CompletedCounter = Meter.CreateCounter<long>(
        LiteBusSagaTelemetry.CompletedInstrumentName);

    /// <summary>
    ///     Gets the counter incremented when a saga instance ends with a failure.
    /// </summary>
    private static readonly Counter<long> FaultedCounter = Meter.CreateCounter<long>(
        LiteBusSagaTelemetry.FaultedInstrumentName);

    /// <summary>
    ///     Starts a span for one saga instance, so a trace follows the instance across its steps.
    /// </summary>
    /// <param name="sagaDefinitionId">The saga definition identifier the span belongs to.</param>
    /// <param name="correlationId">The correlation identifier of the saga instance.</param>
    /// <returns>The started activity, or <see langword="null" /> when no listener records it.</returns>
    public static Activity? StartSagaActivity(string sagaDefinitionId, string correlationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sagaDefinitionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);

        return ActivitySource.StartActivity(
            "saga",
            ActivityKind.Internal,
            default(ActivityContext),
            [
                new KeyValuePair<string, object?>(
                    LiteBusSagaTelemetry.SagaDefinitionAttributeName,
                    sagaDefinitionId),
                new KeyValuePair<string, object?>(LiteBusSagaTelemetry.CorrelationIdAttributeName, correlationId),
            ]);
    }

    /// <summary>
    ///     Starts a span for one orchestration step inside a saga instance.
    /// </summary>
    /// <param name="sagaDefinitionId">The saga definition identifier the step belongs to.</param>
    /// <param name="correlationId">The correlation identifier of the saga instance.</param>
    /// <param name="stepKey">The orchestration step key the span belongs to.</param>
    /// <returns>The started activity, or <see langword="null" /> when no listener records it.</returns>
    public static Activity? StartStepActivity(string sagaDefinitionId, string correlationId, string stepKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sagaDefinitionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(stepKey);

        return ActivitySource.StartActivity(
            "saga.step",
            ActivityKind.Internal,
            default(ActivityContext),
            [
                new KeyValuePair<string, object?>(
                    LiteBusSagaTelemetry.SagaDefinitionAttributeName,
                    sagaDefinitionId),
                new KeyValuePair<string, object?>(LiteBusSagaTelemetry.CorrelationIdAttributeName, correlationId),
                new KeyValuePair<string, object?>(LiteBusSagaTelemetry.StepKeyAttributeName, stepKey),
            ]);
    }

    /// <summary>
    ///     Records that a saga instance started.
    /// </summary>
    /// <param name="sagaDefinitionId">The saga definition identifier the instance belongs to.</param>
    /// <param name="correlationId">The correlation identifier of the saga instance.</param>
    public static void RecordStarted(string sagaDefinitionId, string correlationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sagaDefinitionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);

        StartedCounter.Add(
            1,
            new KeyValuePair<string, object?>(LiteBusSagaTelemetry.SagaDefinitionAttributeName, sagaDefinitionId),
            new KeyValuePair<string, object?>(LiteBusSagaTelemetry.CorrelationIdAttributeName, correlationId));
    }

    /// <summary>
    ///     Records that a saga orchestration step completed.
    /// </summary>
    /// <param name="sagaDefinitionId">The saga definition identifier the step belongs to.</param>
    /// <param name="correlationId">The correlation identifier of the saga instance.</param>
    /// <param name="stepKey">The orchestration step key that completed.</param>
    public static void RecordStepCompleted(string sagaDefinitionId, string correlationId, string stepKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sagaDefinitionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(stepKey);

        StepCompletedCounter.Add(
            1,
            new KeyValuePair<string, object?>(LiteBusSagaTelemetry.SagaDefinitionAttributeName, sagaDefinitionId),
            new KeyValuePair<string, object?>(LiteBusSagaTelemetry.CorrelationIdAttributeName, correlationId),
            new KeyValuePair<string, object?>(LiteBusSagaTelemetry.StepKeyAttributeName, stepKey));
    }

    /// <summary>
    ///     Records that a saga instance was held for a later wakeup.
    /// </summary>
    /// <param name="sagaDefinitionId">The saga definition identifier the instance belongs to.</param>
    /// <param name="correlationId">The correlation identifier of the saga instance.</param>
    /// <param name="reason">The stable reason the instance is held, for example a retry delay.</param>
    public static void RecordHeld(string sagaDefinitionId, string correlationId, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sagaDefinitionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        HeldCounter.Add(
            1,
            new KeyValuePair<string, object?>(LiteBusSagaTelemetry.SagaDefinitionAttributeName, sagaDefinitionId),
            new KeyValuePair<string, object?>(LiteBusSagaTelemetry.CorrelationIdAttributeName, correlationId),
            new KeyValuePair<string, object?>(LiteBusSagaTelemetry.ReasonAttributeName, reason));
    }

    /// <summary>
    ///     Records that a saga instance completed.
    /// </summary>
    /// <param name="sagaDefinitionId">The saga definition identifier the instance belongs to.</param>
    /// <param name="correlationId">The correlation identifier of the saga instance.</param>
    public static void RecordCompleted(string sagaDefinitionId, string correlationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sagaDefinitionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);

        CompletedCounter.Add(
            1,
            new KeyValuePair<string, object?>(LiteBusSagaTelemetry.SagaDefinitionAttributeName, sagaDefinitionId),
            new KeyValuePair<string, object?>(LiteBusSagaTelemetry.CorrelationIdAttributeName, correlationId));
    }

    /// <summary>
    ///     Records that a saga instance ended with a failure.
    /// </summary>
    /// <param name="sagaDefinitionId">The saga definition identifier the instance belongs to.</param>
    /// <param name="correlationId">The correlation identifier of the saga instance.</param>
    /// <param name="reason">The stable reason the instance faulted.</param>
    public static void RecordFaulted(string sagaDefinitionId, string correlationId, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sagaDefinitionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        FaultedCounter.Add(
            1,
            new KeyValuePair<string, object?>(LiteBusSagaTelemetry.SagaDefinitionAttributeName, sagaDefinitionId),
            new KeyValuePair<string, object?>(LiteBusSagaTelemetry.CorrelationIdAttributeName, correlationId),
            new KeyValuePair<string, object?>(LiteBusSagaTelemetry.ReasonAttributeName, reason));
    }
}
