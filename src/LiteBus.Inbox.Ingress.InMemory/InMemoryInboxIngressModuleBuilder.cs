using System;

namespace LiteBus.Inbox.Ingress.InMemory;

/// <summary>
///     Ingress options and consumer switch for services registered by <see cref="InMemoryInboxIngressModule" />.
/// </summary>
/// <example>
///     Register in-memory ingress for payment commands:
///     <code>
///         inbox.UseInMemoryIngress(builder =&gt; builder.UseOptions(new InMemoryInboxIngressOptions
///         {
///             Destination = "payments.place-payment"
///         }));
///     </code>
/// </example>
public sealed class InMemoryInboxIngressModuleBuilder
{
    /// <summary>
    ///     Ingress options registered for the in-memory consumer.
    /// </summary>
    /// <value>
    ///     A new <see cref="InMemoryInboxIngressOptions" /> instance until <see cref="UseOptions(InMemoryInboxIngressOptions)" /> replaces it.
    /// </value>
    public InMemoryInboxIngressOptions Options { get; private set; } = new();

    /// <summary>
    ///     Options for the ingress background loop.
    /// </summary>
    /// <value>
    ///     A new <see cref="TransportInboxIngressHostOptions" /> instance.
    /// </value>
    public TransportInboxIngressHostOptions HostOptions { get; private set; } = new();

    /// <summary>
    ///     Indicates whether <see cref="TransportInboxIngressConsumer" /> is registered.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default. Set to <see langword="false" /> through <see cref="DisableIngressConsumer()" />.
    /// </value>
    public bool EnableIngressConsumer { get; private set; } = true;

    /// <summary>
    ///     Disables registration of the in-memory ingress consumer background service.
    /// </summary>
    /// <returns>The current builder.</returns>
    public InMemoryInboxIngressModuleBuilder DisableIngressConsumer()
    {
        EnableIngressConsumer = false;
        return this;
    }

    /// <summary>
    ///     Replaces the in-memory inbox ingress options.
    /// </summary>
    /// <param name="options">The queue settings.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public InMemoryInboxIngressModuleBuilder UseOptions(InMemoryInboxIngressOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        return this;
    }
}
