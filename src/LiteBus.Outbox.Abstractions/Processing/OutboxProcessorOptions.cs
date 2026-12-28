using LiteBus.Messaging.Abstractions.Processing;

namespace LiteBus.Outbox.Abstractions;

/// <summary>
///     Defines outbox processor settings, including the per-tenant lease cap.
/// </summary>
/// <remarks>
///     <para>
///         These options are read when the processor instance is created. Register separate processor instances with
///         different options when an application needs different publisher identities or batch sizes.
///     </para>
///     <para>
///         Tuning trade-offs: larger <see cref="ProcessorOptions.BatchSize" /> values reduce store round-trips but
///         increase the number of leases held while dispatchers publish. Longer
///         <see cref="ProcessorOptions.LeaseDuration" /> values tolerate slow brokers but delay recovery when a
///         publisher crashes without releasing leases.
///     </para>
/// </remarks>
public sealed record OutboxProcessorOptions : ProcessorOptions
{
    /// <summary>
    ///     Gets the maximum envelopes of one tenant one lease call returns, or <see langword="null" /> for no cap.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default, which applies no per-tenant cap. Unscoped envelopes count as one
    ///     tenant.
    /// </value>
    /// <remarks>
    ///     Set it in a multi-tenant application so one busy tenant cannot fill every batch. The processor passes it to
    ///     the store as <see cref="OutboxLeaseRequest.MaxPerTenant" />.
    /// </remarks>
    public int? MaxLeasedPerTenant { get; init; }
}
