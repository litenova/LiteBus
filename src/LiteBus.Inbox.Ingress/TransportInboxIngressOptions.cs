using LiteBus.Transport.Abstractions;

namespace LiteBus.Inbox.Ingress;

/// <summary>
///     Sets the destination and safety rules for the transport-neutral inbox ingress consumer loop.
/// </summary>
/// <remarks>
///     <para>
///         Identity and idempotency default to the broker delivery id (<c>litebus-message-id</c> header or
///         <see cref="TransportMessage.MessageId" />). With
///         <see cref="TransportInboxIngressSafetyOptions.RequireStableIdentity" /> set to
///         <see langword="true" /> (the default), a delivery without a broker id fails closed, so redelivery after a
///         successful store accept resolves the existing inbox row. Set it to <see langword="false" /> only when
///         generated identity is acceptable and duplicate rows on redelivery can be tolerated.
///     </para>
///     <para>
///         Set <see cref="TransportInboxIngressSafetyOptions.TrustApplicationHeaders" /> to
///         <see langword="true" /> only when the broker binding is authenticated and publishers are trusted.
///         Trusted headers may supply identity (<c>litebus-message-id</c>), override idempotency
///         (<c>litebus-idempotency-key</c>), scope the envelope (<c>tenant-id</c>), and schedule visibility. With
///         <see langword="false" /> (the default), identity and idempotency always derive from the broker delivery id,
///         visibility headers are ignored, and only correlation headers are honored.
///     </para>
///     <para>
///         When store accept succeeds and broker acknowledgement fails, the consumer requeues the delivery for
///         redelivery; stable idempotency absorbs the redelivery into the existing row.
///         <see cref="TransportInboxIngressSafetyOptions.AuthorizeDeliveryAsync" /> can reject a delivery before
///         deserialization.
///     </para>
/// </remarks>
public sealed record TransportInboxIngressOptions
{
    /// <summary>
    ///     Default maximum ingress body size in bytes (4 MiB).
    /// </summary>
    public const int DefaultMaxMessageBytes = TransportInboxIngressSafetyOptions.DefaultMaxMessageBytes;

    /// <summary>
    ///     Destination address the ingress consumer subscribes to.
    /// </summary>
    /// <value>
    ///     Empty string by default.
    /// </value>
    public string Destination { get; init; } = string.Empty;

    /// <summary>
    ///     Optional subscription name for topic-based broker destinations.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default.
    /// </value>
    public string? SubscriptionName { get; init; }

    /// <summary>
    ///     Maximum number of unacknowledged deliveries prefetched where the broker supports native prefetch.
    /// </summary>
    /// <value>
    ///     Default is <c>0</c>.
    /// </value>
    public int PrefetchCount { get; init; }

    /// <summary>
    ///     Number of messages requested per receive call where the transport receives a broker batch.
    /// </summary>
    /// <value>
    ///     Default is <c>1</c> message.
    /// </value>
    public int ReceiveBatchSize { get; init; } = 1;

    /// <summary>
    ///     Optional native callback concurrency where the transport exposes a separate handler limit.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default.
    /// </value>
    public int? MaxConcurrentCalls { get; init; }

    /// <summary>
    ///     Whether the consumer declares the destination before subscribing.
    /// </summary>
    /// <value>
    ///     <see langword="false" /> by default.
    /// </value>
    public bool DeclareDestination { get; init; }

    /// <summary>
    ///     Whether a declared destination should survive broker restarts.
    /// </summary>
    /// <value>
    ///     <see langword="false" /> by default.
    /// </value>
    public bool DurableDestination { get; init; }

    /// <summary>
    ///     Whether failed store writes should be requeued by the broker.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool RequeueOnFailure { get; init; } = true;

    /// <summary>
    ///     Provider-neutral ingress safety settings used by broker adapters.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="TransportInboxIngressSafetyOptions" /> instance.
    /// </value>
    public TransportInboxIngressSafetyOptions Safety { get; init; } = new();
}
