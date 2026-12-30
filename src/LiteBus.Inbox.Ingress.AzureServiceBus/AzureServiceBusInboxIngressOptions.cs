namespace LiteBus.Inbox.Ingress.AzureServiceBus;

/// <summary>
///     Configures Azure Service Bus inbox ingress.
/// </summary>
public sealed record AzureServiceBusInboxIngressOptions
{
    /// <summary>
    ///     Provider-neutral ingress safety settings.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="TransportInboxIngressSafetyOptions" /> instance.
    /// </value>
    public TransportInboxIngressSafetyOptions Safety { get; init; } = new();

    /// <summary>
    ///     Queue or topic name the ingress consumer subscribes to.
    /// </summary>
    /// <value>
    ///     Empty string by default. Must be set before the module builds.
    /// </value>
    public string Destination { get; init; } = string.Empty;

    /// <summary>
    ///     Subscription name when <see cref="Destination" /> identifies a topic.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default, which suits a queue destination.
    /// </value>
    public string? SubscriptionName { get; init; }

    /// <summary>
    ///     Maximum number of unacknowledged deliveries prefetched by the processor.
    /// </summary>
    /// <value>
    ///     Default is <c>0</c>. Negative values are rejected at composition.
    /// </value>
    public int PrefetchCount { get; init; }

    /// <summary>
    ///     Maximum number of Azure Service Bus callbacks that may execute concurrently.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default, which leaves the callback limit unset. Values less than one are rejected at composition.
    /// </value>
    public int? MaxConcurrentCalls { get; init; }

    /// <summary>
    ///     Indicates whether failed store writes are abandoned for retry.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool RequeueOnFailure { get; init; } = true;
}
