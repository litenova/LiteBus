using System.Diagnostics.Metrics;

namespace LiteBus.Outbox;

/// <summary>
///     OpenTelemetry counters for outbox diagnostics probes.
/// </summary>
internal static class OutboxDiagnosticsTelemetry
{
    private static readonly Meter Meter = new(LiteBusOutboxTelemetry.MeterName);

    private static readonly Counter<long> UnavailableCounter =
        Meter.CreateCounter<long>(LiteBusOutboxTelemetry.DiagnosticsUnavailableInstrumentName);

    /// <summary>
    ///     Records that an outbox diagnostics probe could not read queue depth from the store.
    /// </summary>
    public static void RecordUnavailable()
    {
        UnavailableCounter.Add(1);
    }
}
