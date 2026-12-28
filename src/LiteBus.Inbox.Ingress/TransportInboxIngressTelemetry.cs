using System.Diagnostics.Metrics;

namespace LiteBus.Inbox.Ingress;

/// <summary>
///     OpenTelemetry metric instrumentation for transport inbox ingress.
/// </summary>
internal static class TransportInboxIngressTelemetry
{
    private static readonly Meter Meter = new(LiteBusInboxIngressTelemetry.MeterName);

    private static readonly Counter<long> AckFailedAfterAcceptCounter =
        Meter.CreateCounter<long>(LiteBusInboxIngressTelemetry.AckFailedAfterAcceptInstrumentName);

    /// <summary>
    ///     Records that broker acknowledgement failed after the inbox store accepted the delivery.
    /// </summary>
    public static void RecordAckFailedAfterAccept()
    {
        AckFailedAfterAcceptCounter.Add(1);
    }
}
