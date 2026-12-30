using System.Diagnostics.Metrics;
using LiteBus.Outbox;

namespace LiteBus.Outbox.Dispatch.InProcess;

/// <summary>
///     OpenTelemetry counters for in-dispatch reaction retries after storage conflicts.
/// </summary>
/// <remarks>
///     Reuses the outbox meter, so <c>LiteBus.Outbox.Extensions.OpenTelemetry</c> needs no change.
/// </remarks>
internal static class OutboxReactionRetryTelemetry
{
    private static readonly Meter Meter = new(LiteBusOutboxTelemetry.MeterName);

    private static readonly Counter<long> RetryCounter =
        Meter.CreateCounter<long>(LiteBusOutboxTelemetry.ReactionRetryInstrumentName);

    private static readonly Counter<long> ExhaustedCounter =
        Meter.CreateCounter<long>(LiteBusOutboxTelemetry.ReactionRetryExhaustedInstrumentName);

    /// <summary>
    ///     Records that one conflicted reaction publishes again inside the same dispatch.
    /// </summary>
    public static void RecordRetry()
    {
        RetryCounter.Add(1);
    }

    /// <summary>
    ///     Records that one dispatch met a storage conflict it does not retry in dispatch.
    /// </summary>
    public static void RecordExhausted()
    {
        ExhaustedCounter.Add(1);
    }
}
