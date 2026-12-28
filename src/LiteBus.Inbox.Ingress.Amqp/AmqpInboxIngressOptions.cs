namespace LiteBus.Inbox.Ingress.Amqp;

/// <summary>
///     Configures the AMQP inbox ingress consumer.
/// </summary>
/// <remarks>
///     <para>
///         AMQP ingress maps RabbitMQ message identifiers to broker-scoped inbox identity and idempotency through
///         <see cref="TransportInboxIngressSafetyOptions.RequireStableIdentity" /> and
///         <see cref="TransportInboxIngressSafetyOptions.TrustApplicationHeaders" /> on <see cref="Safety" />. When
///         <see cref="TransportInboxIngressSafetyOptions.TrustApplicationHeaders" /> is <see langword="false" /> (the
///         default), the broker delivery id
///         drives deduplication even when publishers attach LiteBus application headers.
///     </para>
///     <para>
///         When store accept succeeds but the AMQP acknowledgement fails, the ingress consumer requeues the delivery so
///         RabbitMQ redelivery is idempotently absorbed by the existing inbox row.
///     </para>
/// </remarks>
public sealed record AmqpInboxIngressOptions
{
    /// <summary>
    ///     Provider-neutral ingress safety settings.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="TransportInboxIngressSafetyOptions" /> instance.
    /// </value>
    public TransportInboxIngressSafetyOptions Safety { get; init; } = new();

    /// <summary>
    ///     Queue name the ingress consumer subscribes to.
    /// </summary>
    /// <value>
    ///     Empty string by default. Must be set before the module builds.
    /// </value>
    public string QueueName { get; init; } = string.Empty;

    /// <summary>
    ///     Maximum number of unacknowledged deliveries prefetched by the broker.
    /// </summary>
    /// <value>
    ///     Default is <c>10</c> deliveries.
    /// </value>
    public ushort PrefetchCount { get; init; } = 10;

    /// <summary>
    ///     Indicates whether the consumer declares the queue before subscribing.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool DeclareQueue { get; init; } = true;

    /// <summary>
    ///     Indicates whether a declared queue survives broker restarts.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool DurableQueue { get; init; } = true;

    /// <summary>
    ///     Indicates whether failed store writes are requeued by the broker.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool RequeueOnFailure { get; init; } = true;

}
