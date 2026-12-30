using System;
using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga.Storage.EntityFrameworkCore;

/// <summary>
///     Stores one durable saga state row in Entity Framework Core.
/// </summary>
public sealed class SagaStateEntity
{
    /// <summary>
    ///     Correlation identifier grouping messages for one saga instance.
    /// </summary>
    public string CorrelationId { get; set; } = string.Empty;

    /// <summary>
    ///     Stable saga definition identifier.
    /// </summary>
    public string SagaType { get; set; } = string.Empty;

    /// <summary>
    ///     Normalized tenant identifier, using <see cref="string.Empty" /> for unscoped tenants.
    /// </summary>
    public string TenantId { get; set; } = string.Empty;

    /// <summary>
    ///     Serialized saga state payload.
    /// </summary>
    public string StateJson { get; set; } = string.Empty;

    /// <summary>
    ///     Optimistic concurrency version incremented on each save and completion.
    /// </summary>
    public int OptimisticLockVersion { get; set; }

    /// <summary>
    ///     Lifecycle state stored for the saga instance. Completion is
    ///     <see cref="SagaStatus.Completed" />; no separate completion flag is stored.
    /// </summary>
    public SagaStatus Status { get; set; }

    /// <summary>
    ///     Optional reason stored alongside a non-running lifecycle state, such as why a saga is held.
    /// </summary>
    public string? StatusReason { get; set; }

    /// <summary>
    ///     Identifier of the most recent durable message applied to this saga row.
    /// </summary>
    public Guid? LastAppliedMessageId { get; set; }

    /// <summary>
    ///     UTC timestamp when the saga row was created.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    ///     UTC timestamp when the saga row was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAt { get; set; }
}
