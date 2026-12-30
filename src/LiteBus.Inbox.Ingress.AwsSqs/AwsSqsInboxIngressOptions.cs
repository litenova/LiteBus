namespace LiteBus.Inbox.Ingress.AwsSqs;

/// <summary>
///     Configures AWS SQS inbox ingress.
/// </summary>
public sealed record AwsSqsInboxIngressOptions
{
    /// <summary>
    ///     Provider-neutral ingress safety settings.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="TransportInboxIngressSafetyOptions" /> instance.
    /// </value>
    public TransportInboxIngressSafetyOptions Safety { get; init; } = new();

    /// <summary>
    ///     Queue URL the ingress consumer polls.
    /// </summary>
    /// <value>
    ///     Empty string by default. Must be set before the module builds.
    /// </value>
    public string Destination { get; init; } = string.Empty;

    /// <summary>
    ///     Maximum number of messages requested per receive call.
    /// </summary>
    /// <value>
    ///     Default is <c>1</c> message. Values outside one through ten are rejected at composition.
    /// </value>
    public int ReceiveBatchSize { get; init; } = 1;

    /// <summary>
    ///     Indicates whether failed store writes return messages for retry.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool RequeueOnFailure { get; init; } = true;
}
