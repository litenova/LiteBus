using System;
using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga.Storage.PostgreSql;

/// <summary>
///     One saga row read from PostgreSQL storage before state deserialization.
/// </summary>
/// <param name="StateJson">The serialized saga state payload.</param>
/// <param name="Version">The optimistic lock version stored for the row.</param>
/// <param name="Status">The lifecycle state stored for the row; completion is <see cref="SagaStatus.Completed" />.</param>
/// <param name="StatusReason">The status reason stored for the row.</param>
/// <param name="LastAppliedMessageId">The durable inbox message identifier most recently applied to the row.</param>
internal sealed record SagaRowSnapshot(
    string StateJson,
    int Version,
    SagaStatus Status,
    string? StatusReason,
    Guid? LastAppliedMessageId);
