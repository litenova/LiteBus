using System;
using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace LiteBus.Outbox;

/// <summary>
///     OpenTelemetry activity and metric instrumentation for outbox processing.
/// </summary>
/// <remarks>
///     Pass-level counter instrument names are stable and documented in
///     <c>site/content/docs/architecture/README.md</c> as internal-only until promoted to
///     <see cref="LiteBusOutboxTelemetry" /> public constants.
/// </remarks>
internal static class OutboxProcessorTelemetry
{
    private const string PassInstrumentName = "litebus.outbox.processor.passes";

    private const string PublishedInstrumentName = "litebus.outbox.processor.published";

    private const string FailedInstrumentName = "litebus.outbox.processor.failed";

    private const string DeadLetteredInstrumentName = "litebus.outbox.processor.dead_lettered";

    private const string LoopErrorInstrumentName = "litebus.outbox.processor.loop_errors";

    public static readonly ActivitySource ActivitySource = new(LiteBusOutboxTelemetry.ActivitySourceName);

    private static readonly Meter Meter = new(LiteBusOutboxTelemetry.MeterName);

    private static readonly Counter<long> PassCounter = Meter.CreateCounter<long>(PassInstrumentName);

    private static readonly Counter<long> PublishedCounter = Meter.CreateCounter<long>(PublishedInstrumentName);

    private static readonly Counter<long> FailedCounter = Meter.CreateCounter<long>(FailedInstrumentName);

    private static readonly Counter<long> DeadLetteredCounter = Meter.CreateCounter<long>(DeadLetteredInstrumentName);

    private static readonly Counter<long> LoopErrorCounter = Meter.CreateCounter<long>(LoopErrorInstrumentName);

    private static readonly Counter<long> LeaseLostCounter =
        Meter.CreateCounter<long>(LiteBusOutboxTelemetry.ProcessorLeaseLostInstrumentName);

    private static readonly Counter<long> PersistSkippedCounter =
        Meter.CreateCounter<long>(LiteBusOutboxTelemetry.ProcessorPersistSkippedInstrumentName);

    private static readonly Counter<long> LeasesAcquiredCounter =
        Meter.CreateCounter<long>(LiteBusOutboxTelemetry.ProcessorLeasesAcquiredInstrumentName);

    private static readonly Counter<long> PersistRejectedCounter =
        Meter.CreateCounter<long>(LiteBusOutboxTelemetry.ProcessorPersistRejectedInstrumentName);

    private static readonly Counter<long> PersistFailedCounter =
        Meter.CreateCounter<long>(LiteBusOutboxTelemetry.ProcessorPersistFailedInstrumentName);

    private static readonly Histogram<double> DispatchDurationHistogram =
        Meter.CreateHistogram<double>(LiteBusOutboxTelemetry.ProcessorDispatchDurationInstrumentName, "ms");

    /// <summary>
    ///     Records that the outbox processor background loop caught an unhandled exception.
    /// </summary>
    public static void RecordLoopError()
    {
        LoopErrorCounter.Add(1);
    }

    /// <summary>
    ///     Records that outbox lease renewal failed and publication was canceled.
    /// </summary>
    public static void RecordLeaseLost()
    {
        LeaseLostCounter.Add(1);
    }

    /// <summary>
    ///     Records that terminal persist skipped a message because the active lease no longer matched.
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
    ///     Records the number of outbox messages leased during one processor pass.
    /// </summary>
    /// <param name="leasedCount">The number of messages leased.</param>
    public static void RecordLeasesAcquired(int leasedCount)
    {
        if (leasedCount > 0)
        {
            LeasesAcquiredCounter.Add(leasedCount);
        }
    }

    /// <summary>
    ///     Records outbox publication duration for one message.
    /// </summary>
    /// <param name="duration">The publication duration.</param>
    public static void RecordDispatchDuration(TimeSpan duration)
    {
        DispatchDurationHistogram.Record(duration.TotalMilliseconds);
    }

    /// <summary>
    ///     Records pass-level metrics after one processor pass completes.
    /// </summary>
    /// <param name="leasedCount">The number of messages leased during the pass.</param>
    /// <param name="publishedCount">The number of messages marked published.</param>
    /// <param name="failedCount">The number of messages marked failed.</param>
    /// <param name="deadLetteredCount">The number of messages moved to dead letter.</param>
    public static void RecordPass(int leasedCount, int publishedCount, int failedCount, int deadLetteredCount)
    {
        PassCounter.Add(1);
        PublishedCounter.Add(publishedCount);
        FailedCounter.Add(failedCount);
        DeadLetteredCounter.Add(deadLetteredCount);
    }
}
