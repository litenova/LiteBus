using System;
using LiteBus.Inbox.Abstractions;

namespace LiteBus.Inbox.Storage.EntityFrameworkCore;

/// <summary>
///     Entity Framework Core persistence model for one inbox command row.
/// </summary>
/// <remarks>
///     Maps one-to-one to <see cref="InboxEnvelope" /> fields. Applications own migrations; apply
///     <see cref="InboxEntityFrameworkCoreModelExtensions.GetModelBuilderConfiguration" /> in
///     <c>OnModelCreating</c> or call the same fluent configuration from a design-time factory.
/// </remarks>
public sealed class InboxMessageEntity
{
    /// <summary>
    ///     Unique persisted command identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    ///     Stable command contract name.
    /// </summary>
    public string ContractName { get; set; } = string.Empty;

    /// <summary>
    ///     Command contract version.
    /// </summary>
    public int ContractVersion { get; set; }

    /// <summary>
    ///     Serialized command payload stored as JSON text.
    /// </summary>
    public string Payload { get; set; } = string.Empty;

    /// <summary>
    ///     UTC instant when the command was accepted.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    ///     Earliest UTC instant at which the command may be processed.
    /// </summary>
    public DateTimeOffset? VisibleAfter { get; set; }

    /// <summary>
    ///     Number of processing attempts.
    /// </summary>
    public int AttemptCount { get; set; }

    /// <summary>
    ///     Current processing status.
    /// </summary>
    public InboxStatus Status { get; set; }

    /// <summary>
    ///     Idempotency key; <see langword="null" /> when the command carries none.
    /// </summary>
    public string? IdempotencyKey { get; set; }

    /// <summary>
    ///     Processing lease owner; <see langword="null" /> when no lease is held.
    /// </summary>
    public string? LeaseOwner { get; set; }

    /// <summary>
    ///     Monotonic lease fencing generation.
    /// </summary>
    /// <remarks>
    ///     Configured as an Entity Framework concurrency token, so a tracked update that lost a lease race fails
    ///     instead of overwriting the row claimed by the new holder.
    /// </remarks>
    public long LeaseGeneration { get; set; }

    /// <summary>
    ///     UTC instant when the processing lease expires; <see langword="null" /> when no lease is held.
    /// </summary>
    public DateTimeOffset? LeaseExpiresAt { get; set; }

    /// <summary>
    ///     Latest processing error; <see langword="null" /> when none is recorded.
    /// </summary>
    public string? LastError { get; set; }

    /// <summary>
    ///     Correlation identifier; <see langword="null" /> when the command carries none.
    /// </summary>
    public string? CorrelationId { get; set; }

    /// <summary>
    ///     Causation identifier; <see langword="null" /> when the command carries none.
    /// </summary>
    public string? CausationId { get; set; }

    /// <summary>
    ///     Tenant identifier; <see langword="null" /> when the command is unscoped.
    /// </summary>
    public string? TenantId { get; set; }

    /// <summary>
    ///     Distributed trace context stored as JSON text; <see langword="null" /> when none is recorded.
    /// </summary>
    public string? TraceContext { get; set; }

    /// <summary>
    ///     UTC instant when the command reached the completed state; <see langword="null" /> until then.
    /// </summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>
    ///     UTC instant of the most recent processing attempt; <see langword="null" /> before the first attempt.
    /// </summary>
    public DateTimeOffset? LastAttemptedAt { get; set; }

    /// <summary>
    ///     UTC instant when the command first entered a failed state; <see langword="null" /> until then.
    /// </summary>
    public DateTimeOffset? FirstFailedAt { get; set; }

    /// <summary>
    ///     UTC instant when the command was dead-lettered; <see langword="null" /> until then.
    /// </summary>
    public DateTimeOffset? DeadLetteredAt { get; set; }

    /// <summary>
    ///     Lease owner recorded from the most recent processing attempt; <see langword="null" /> before the first attempt.
    /// </summary>
    public string? LastLeaseOwner { get; set; }

    /// <summary>
    ///     Error classification from the most recent failure; <see langword="null" /> when none is recorded.
    /// </summary>
    public string? ErrorType { get; set; }
}
