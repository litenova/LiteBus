using System;
using System.Diagnostics;
using LiteBus.Messaging.Abstractions.DurableMessaging;

namespace LiteBus.Inbox.Abstractions;

/// <summary>
///     Records acceptance of one message into the inbox in typed form.
/// </summary>
/// <typeparam name="TMessage">The accepted message type recorded on the receipt.</typeparam>
/// <remarks>
///     Typed form of <see cref="InboxReceipt" /> for single-message acceptance. Batch acceptance APIs return the
///     non-generic form.
/// </remarks>
[DebuggerDisplay("Id = {Id}, Outcome = {Outcome}")]
public sealed record InboxReceipt<TMessage> where TMessage : notnull
{
    /// <summary>
    ///     Gets the unique message identifier that processors and tracking endpoints can use.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    ///     Gets the CLR message type that was accepted. For closed generic messages, this is the closed runtime type.
    /// </summary>
    public required Type MessageType { get; init; }

    /// <summary>
    ///     Gets the stable contract name and version stored with the payload.
    /// </summary>
    public required MessageContractReference Contract { get; init; }

    /// <summary>
    ///     Gets the UTC timestamp when the message was accepted by the store.
    /// </summary>
    public required DateTimeOffset AcceptedAt { get; init; }

    /// <summary>
    ///     Gets the distributed tracing metadata copied from acceptance metadata or from the stored duplicate row.
    /// </summary>
    public required MessageTrace Trace { get; init; }

    /// <summary>
    ///     Gets the tenant isolation metadata copied from acceptance metadata or from the stored duplicate row.
    /// </summary>
    public required TenantScope Tenant { get; init; }

    /// <summary>
    ///     Gets whether the store accepted a new row or returned an existing one for the supplied idempotency metadata.
    /// </summary>
    public InboxAcceptOutcome Outcome { get; init; } = InboxAcceptOutcome.Accepted;
}
