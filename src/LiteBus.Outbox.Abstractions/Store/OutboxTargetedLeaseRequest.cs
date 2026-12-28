using System;
using System.Collections.Generic;

namespace LiteBus.Outbox.Abstractions;

/// <summary>
///     Carries the parameters identifying the specific outbox messages one targeted lease call may claim.
/// </summary>
public sealed record OutboxTargetedLeaseRequest
{
    /// <summary>
    ///     Gets the identifiers of the messages to lease.
    /// </summary>
    public required IReadOnlyList<Guid> MessageIds { get; init; }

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
    ///     Gets the optional tenant identifier restricting leasing to one tenant partition, with the same meaning as
    ///     <see cref="OutboxLeaseRequest.TenantId" />.
    /// </summary>
    public string? TenantId { get; init; }
}
