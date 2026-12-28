using System;
using LiteBus.Outbox.Abstractions;

namespace LiteBus.Outbox.Storage.EntityFrameworkCore;

/// <summary>
///     Stores one outbox message row in Entity Framework Core.
/// </summary>
/// <remarks>
///     Maps one-to-one to <see cref="OutboxEnvelope" /> fields. Applications own migrations; apply
///     <see cref="OutboxEntityFrameworkCoreModelExtensions.GetModelBuilderConfiguration" /> in
///     <c>OnModelCreating</c> or call the same fluent configuration from a design-time factory.
/// </remarks>
public sealed class OutboxMessageEntity
{
    /// <summary>
    ///     Unique outbox message identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    ///     Stable event contract name.
    /// </summary>
    public string ContractName { get; set; } = string.Empty;

    /// <summary>
    ///     Event contract version.
    /// </summary>
    public int ContractVersion { get; set; }

    /// <summary>
    ///     Serialized event payload stored as JSON text.
    /// </summary>
    public string Payload { get; set; } = string.Empty;

    /// <summary>
    ///     Optional topic or channel used by external dispatchers.
    /// </summary>
    public string? Topic { get; set; }

    /// <summary>
    ///     Full name of the single event handler the row is addressed to, when per-handler delivery wrote it.
    /// </summary>
    public string? Handler { get; set; }

    /// <summary>
    ///     UTC timestamp when the event was stored.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    ///     Earliest UTC timestamp at which the message may be published.
    /// </summary>
    public DateTimeOffset? VisibleAfter { get; set; }

    /// <summary>
    ///     Current publication status.
    /// </summary>
    public OutboxStatus Status { get; set; }

    /// <summary>
    ///     Number of publication attempts.
    /// </summary>
    public int AttemptCount { get; set; }

    /// <summary>
    ///     Optional publication lease owner.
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
    ///     Optional UTC timestamp when the publication lease expires.
    /// </summary>
    public DateTimeOffset? LeaseExpiresAt { get; set; }

    /// <summary>
    ///     Optional latest publication error.
    /// </summary>
    public string? LastError { get; set; }

    /// <summary>
    ///     Optional correlation identifier.
    /// </summary>
    public string? CorrelationId { get; set; }

    /// <summary>
    ///     Optional causation identifier.
    /// </summary>
    public string? CausationId { get; set; }

    /// <summary>
    ///     Optional tenant identifier.
    /// </summary>
    public string? TenantId { get; set; }

    /// <summary>
    ///     Optional idempotency key used to collapse duplicate enqueue attempts.
    /// </summary>
    public string? IdempotencyKey { get; set; }

    /// <summary>
    ///     Optional distributed trace context stored as JSON text.
    /// </summary>
    public string? TraceContext { get; set; }

    /// <summary>
    ///     Optional UTC timestamp when the message reached the published state.
    /// </summary>
    public DateTimeOffset? PublishedAt { get; set; }

    /// <summary>
    ///     Optional UTC timestamp of the most recent publication attempt.
    /// </summary>
    public DateTimeOffset? LastAttemptedAt { get; set; }

    /// <summary>
    ///     Optional UTC timestamp when the message first entered a failed state.
    /// </summary>
    public DateTimeOffset? FirstFailedAt { get; set; }

    /// <summary>
    ///     Optional UTC timestamp when the message was dead-lettered.
    /// </summary>
    public DateTimeOffset? DeadLetteredAt { get; set; }

    /// <summary>
    ///     Optional lease owner recorded from the most recent publication attempt.
    /// </summary>
    public string? LastLeaseOwner { get; set; }

    /// <summary>
    ///     Optional error classification from the most recent failure.
    /// </summary>
    public string? ErrorType { get; set; }
}
