namespace LiteBus.Inbox.Ingress.InMemory;

/// <summary>
///     Configures in-memory inbox ingress.
/// </summary>
public sealed record InMemoryInboxIngressOptions
{
    /// <summary>
    ///     Provider-neutral ingress safety settings.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="TransportInboxIngressSafetyOptions" /> instance.
    /// </value>
    public TransportInboxIngressSafetyOptions Safety { get; init; } = new();

    /// <summary>
    ///     Logical queue name the ingress consumer subscribes to.
    /// </summary>
    /// <value>
    ///     Empty string by default. Must be set before the module builds.
    /// </value>
    public string Destination { get; init; } = string.Empty;

    /// <summary>
    ///     Indicates whether failed store writes re-enqueue deliveries.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool RequeueOnFailure { get; init; } = true;
}
