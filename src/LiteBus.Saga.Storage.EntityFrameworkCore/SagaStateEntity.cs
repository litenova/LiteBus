using System;
using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga.Storage.EntityFrameworkCore;

/// <summary>
///     Entity Framework Core persistence model for one durable saga state row.
/// </summary>
public sealed class SagaStateEntity
{
    /// <summary>
    ///     Gets or sets the correlation identifier grouping messages for one saga instance.
    /// </summary>
    public string CorrelationId { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the stable saga definition identifier.
    /// </summary>
    public string SagaType { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the normalized tenant identifier, using <see cref="string.Empty" /> for unscoped tenants.
    /// </summary>
    public string TenantId { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the serialized saga state payload.
    /// </summary>
    public string StateJson { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the optimistic concurrency version incremented on each save and completion.
    /// </summary>
    public int OptimisticLockVersion { get; set; }

    /// <summary>
    ///     Gets or sets the lifecycle state stored for the saga instance. Completion is
    ///     <see cref="SagaStatus.Completed" />; no separate completion flag is stored.
    /// </summary>
    public SagaStatus Status { get; set; }

    /// <summary>
    ///     Gets or sets the optional reason stored alongside a non-running lifecycle state, for example why a saga is held.
    /// </summary>
    public string? StatusReason { get; set; }

    /// <summary>
    ///     Gets or sets the identifier of the most recent durable message applied to this saga row.
    /// </summary>
    public Guid? LastAppliedMessageId { get; set; }

    /// <summary>
    ///     Gets or sets the UTC timestamp when the saga row was created.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    ///     Gets or sets the UTC timestamp when the saga row was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAt { get; set; }
}
