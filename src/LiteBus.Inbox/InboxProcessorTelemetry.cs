using System;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Inbox;

/// <summary>
///     OpenTelemetry activity and metric instrumentation for inbox processing.
/// </summary>
/// <remarks>
///     Pass-level counter instrument names are stable and documented in
///     <c>site/content/docs/architecture/README.md</c> as internal-only until promoted to
///     <see cref="LiteBusInboxTelemetry" /> public constants.
/// </remarks>
internal static class InboxProcessorTelemetry
{
    private const string PassInstrumentName = "litebus.inbox.processor.passes";

    private const string SucceededInstrumentName = "litebus.inbox.processor.succeeded";

    private const string FailedInstrumentName = "litebus.inbox.processor.failed";

    private const string DeadLetteredInstrumentName = "litebus.inbox.processor.dead_lettered";

    private const string LoopErrorInstrumentName = "litebus.inbox.processor.loop_errors";

    public static readonly ActivitySource ActivitySource = new(LiteBusInboxTelemetry.ActivitySourceName);

    private static readonly Meter Meter = new(LiteBusInboxTelemetry.MeterName);

    private static readonly Counter<long> PassCounter = Meter.CreateCounter<long>(PassInstrumentName);

    private static readonly Counter<long> SucceededCounter = Meter.CreateCounter<long>(SucceededInstrumentName);

    private static readonly Counter<long> FailedCounter = Meter.CreateCounter<long>(FailedInstrumentName);

    private static readonly Counter<long> DeadLetteredCounter = Meter.CreateCounter<long>(DeadLetteredInstrumentName);

    private static readonly Counter<long> LoopErrorCounter = Meter.CreateCounter<long>(LoopErrorInstrumentName);

    private static readonly Counter<long> LeaseLostCounter =
        Meter.CreateCounter<long>(LiteBusInboxTelemetry.ProcessorLeaseLostInstrumentName);

    private static readonly Counter<long> PersistSkippedCounter =
        Meter.CreateCounter<long>(LiteBusInboxTelemetry.ProcessorPersistSkippedInstrumentName);

    private static readonly Counter<long> LeasesAcquiredCounter =
        Meter.CreateCounter<long>(LiteBusInboxTelemetry.ProcessorLeasesAcquiredInstrumentName);

    private static readonly Counter<long> PersistRejectedCounter =
        Meter.CreateCounter<long>(LiteBusInboxTelemetry.ProcessorPersistRejectedInstrumentName);

    private static readonly Counter<long> PersistFailedCounter =
        Meter.CreateCounter<long>(LiteBusInboxTelemetry.ProcessorPersistFailedInstrumentName);

    private static readonly Histogram<double> DispatchDurationHistogram =
        Meter.CreateHistogram<double>(LiteBusInboxTelemetry.ProcessorDispatchDurationInstrumentName, "ms");

    /// <summary>
    ///     Records that the inbox processor background loop caught an unhandled exception.
    /// </summary>
    public static void RecordLoopError()
    {
        LoopErrorCounter.Add(1);
    }

    /// <summary>
    ///     Records that inbox lease renewal failed and dispatch was canceled.
    /// </summary>
    public static void RecordLeaseLost()
    {
        LeaseLostCounter.Add(1);
    }

    /// <summary>
    ///     Records that terminal persist skipped an envelope because the active lease no longer matched.
    /// </summary>
    public static void RecordPersistSkipped()
    {
        PersistSkippedCounter.Add(1);
        PersistRejectedCounter.Add(1);
    }

    /// <summary>
    ///     Records that terminal persist threw and the processor continued with remaining envelopes.
    /// </summary>
    public static void RecordPersistFailed()
    {
        PersistFailedCounter.Add(1);
    }

    /// <summary>
    ///     Records the number of inbox envelopes leased during one processor pass.
    /// </summary>
    /// <param name="leasedCount">The number of envelopes leased.</param>
    public static void RecordLeasesAcquired(int leasedCount)
    {
        if (leasedCount > 0)
        {
            LeasesAcquiredCounter.Add(leasedCount);
        }
    }

    /// <summary>
    ///     Records inbox dispatch duration for one envelope.
    /// </summary>
    /// <param name="duration">The dispatch duration.</param>
    public static void RecordDispatchDuration(TimeSpan duration)
    {
        DispatchDurationHistogram.Record(duration.TotalMilliseconds);
    }

    /// <summary>
    ///     Records pass-level metrics after one processor pass completes.
    /// </summary>
    /// <param name="leasedCount">The number of envelopes leased during the pass.</param>
    /// <param name="succeededCount">The number of envelopes marked completed.</param>
    /// <param name="failedCount">The number of envelopes marked failed.</param>
    /// <param name="deadLetteredCount">The number of envelopes moved to dead letter.</param>
    public static void RecordPass(int leasedCount, int succeededCount, int failedCount, int deadLetteredCount)
    {
        PassCounter.Add(1);
        SucceededCounter.Add(succeededCount);
        FailedCounter.Add(failedCount);
        DeadLetteredCounter.Add(deadLetteredCount);
    }
}
