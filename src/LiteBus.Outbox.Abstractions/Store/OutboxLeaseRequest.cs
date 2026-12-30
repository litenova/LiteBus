using System;

namespace LiteBus.Outbox.Abstractions;

/// <summary>
///     Carries the parameters for one outbox lease call over pending messages.
/// </summary>
public sealed record OutboxLeaseRequest
{
    /// <summary>
    ///     Gets the maximum number of messages one lease call returns.
    /// </summary>
    public required int BatchSize { get; init; }

    /// <summary>
    ///     Gets the identifier of the lease owner recorded on leased messages.
    /// </summary>
    public required string LeaseOwner { get; init; }

    /// <summary>
    ///     Gets the UTC timestamp the store uses for lease checks.
    /// </summary>
    public required DateTimeOffset Now { get; init; }

    /// <summary>
    ///     Gets the duration of the publication lease.
    /// </summary>
    public required TimeSpan LeaseDuration { get; init; }

    /// <summary>
    ///     Gets the optional tenant identifier restricting leasing to one tenant partition. A <see langword="null" /> value
    ///     means no tenant restriction; an empty or blank string leases only unscoped rows. Stored and requested
    ///     tenants compare through
    ///     <see cref="LiteBus.Messaging.Abstractions.DurableMessaging.DurableTenantId" /> normalization.
    /// </summary>
    public string? TenantId { get; init; }

    /// <summary>
    ///     Gets the maximum envelopes of one tenant one lease call returns, or <see langword="null" /> for no cap.
    /// </summary>
    /// <remarks>
    ///     Unscoped envelopes count as one tenant. With a cap, one busy tenant cannot fill every batch while other
    ///     tenants wait. Envelopes past the cap stay pending and are leased by a later call, in the store's usual order.
    /// </remarks>
    public int? MaxPerTenant { get; init; }
}
