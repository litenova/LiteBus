using System;
using LiteBus.Inbox.Abstractions;

namespace LiteBus.Inbox.Dispatch;

/// <summary>
///     Destination, content type, persistence, and routing settings for <see cref="TransportInboxDispatcher" />.
/// </summary>
public sealed class TransportInboxDispatcherOptions
{
    /// <summary>
    ///     Default destination address for published inbox envelopes.
    /// </summary>
    /// <value>
    ///     Empty string by default. For AMQP this is the exchange name; use an empty string for the default direct
    ///     exchange that routes by queue name.
    /// </value>
    public string DefaultDestination { get; set; } = string.Empty;

    /// <summary>
    ///     MIME content type written to transport message properties.
    /// </summary>
    /// <value>
    ///     Default is <c>application/json</c>.
    /// </value>
    public string ContentType { get; set; } = "application/json";

    /// <summary>
    ///     Indicates whether the broker persists published messages.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool Persistent { get; set; } = true;

    /// <summary>
    ///     Indicates whether an unroutable publish fails instead of being dropped.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool Mandatory { get; set; } = true;

    /// <summary>
    ///     Route resolver invoked for each envelope, or <see langword="null" /> to use the contract name as the route.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default. When unset, the dispatcher uses
    ///     <see cref="InboxEnvelope.ContractName" /> as the route.
    /// </value>
    public Func<InboxEnvelope, string>? ResolveRoute { get; set; }

    /// <summary>
    ///     Indicates whether dispatch deserializes each payload to validate contract wiring before publish.
    /// </summary>
    /// <value>
    ///     <see langword="false" /> by default. When <see langword="true" />, dispatch validates payloads by deserializing
    ///     them before publishing the stored bytes to the transport.
    /// </value>
    public bool ValidatePayloadBeforeDispatch { get; set; }
}
