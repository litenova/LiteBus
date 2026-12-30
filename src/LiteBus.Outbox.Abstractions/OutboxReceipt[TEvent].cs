using System;
using System.Diagnostics;
using LiteBus.Messaging.Abstractions.DurableMessaging;

namespace LiteBus.Outbox.Abstractions;

/// <summary>
///     Records acceptance of one event into the outbox in typed form.
/// </summary>
/// <remarks>
///     Typed form of <see cref="OutboxReceipt" /> for single-event enqueue. Batch enqueue APIs return the
///     non-generic form.
/// </remarks>
/// <typeparam name="TEvent">The message type associated with the receipt.</typeparam>
[DebuggerDisplay("Id = {Id}, Outcome = {Outcome}")]
public sealed record OutboxReceipt<TEvent>
    where TEvent : notnull
{
    /// <summary>
    ///     Gets the unique outbox message identifier used by processors and operational tooling.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    ///     Gets the CLR message type that was stored. For closed generic types, this is the closed runtime type.
    /// </summary>
    public required Type MessageType { get; init; }

    /// <summary>
    ///     Gets the stable event contract reference stored with the payload.
    /// </summary>
    public required MessageContractReference Contract { get; init; }

    /// <summary>
    ///     Gets the UTC timestamp when the event was accepted by the store.
    /// </summary>
    public required DateTimeOffset StoredAt { get; init; }

    /// <summary>
    ///     Gets the distributed trace metadata copied from enqueue metadata or from the stored duplicate row.
    ///     Default is <c>MessageTrace.None.Instance</c>.
    /// </summary>
    public MessageTrace Trace { get; init; } = MessageTrace.None.Instance;

    /// <summary>
    ///     Gets the tenant isolation metadata copied from enqueue metadata or from the stored duplicate row.
    ///     Default is <c>TenantScope.Unscoped.Instance</c>.
    /// </summary>
    public TenantScope Tenant { get; init; } = TenantScope.Unscoped.Instance;

    /// <summary>
    ///     Gets whether the store enqueued a new row or returned an existing one for the supplied idempotency metadata.
    ///     Default is <see cref="OutboxEnqueueOutcome.Enqueued" />.
    /// </summary>
    public OutboxEnqueueOutcome Outcome { get; init; } = OutboxEnqueueOutcome.Enqueued;
}
