namespace LiteBus.Inbox.Ingress.Kafka;

/// <summary>
///     Sets the Kafka destination, requeue behavior, and safety rules for inbox ingress.
/// </summary>
public sealed record KafkaInboxIngressOptions
{
    /// <summary>
    ///     Provider-neutral ingress safety settings.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="TransportInboxIngressSafetyOptions" /> instance.
    /// </value>
    public TransportInboxIngressSafetyOptions Safety { get; init; } = new();

    /// <summary>
    ///     Kafka topic name the ingress consumer subscribes to.
    /// </summary>
    /// <value>
    ///     Empty string by default. Module build fails when the destination is blank.
    /// </value>
    public string Destination { get; init; } = string.Empty;

    /// <summary>
    ///     Whether a failed store write leaves offsets uncommitted for retry.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool RequeueOnFailure { get; init; } = true;
}
