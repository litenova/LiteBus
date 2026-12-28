using System;

namespace LiteBus.Inbox.Ingress.AzureServiceBus;

/// <summary>
///     Ingress options and consumer switch for services registered by <see cref="AzureServiceBusInboxIngressModule" />.
/// </summary>
/// <example>
///     Register Azure Service Bus ingress for payment commands:
///     <code>
///         inbox.UseAzureServiceBusIngress(builder =&gt; builder.UseOptions(new AzureServiceBusInboxIngressOptions
///         {
///             Destination = "payments.place-payment"
///         }));
///     </code>
/// </example>
public sealed class AzureServiceBusInboxIngressModuleBuilder
{
    /// <summary>
    ///     Ingress options registered for the Service Bus consumer.
    /// </summary>
    /// <value>
    ///     Unset until <see cref="UseOptions(AzureServiceBusInboxIngressOptions)" /> supplies options. The module fails to build while unset.
    /// </value>
    public AzureServiceBusInboxIngressOptions Options { get; private set; } = null!;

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
    ///     Disables registration of the Service Bus ingress consumer background service.
    /// </summary>
    /// <returns>The current builder.</returns>
    public AzureServiceBusInboxIngressModuleBuilder DisableIngressConsumer()
    {
        EnableIngressConsumer = false;
        return this;
    }

    /// <summary>
    ///     Replaces the Azure Service Bus inbox ingress options.
    /// </summary>
    /// <param name="options">The connection and destination settings.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public AzureServiceBusInboxIngressModuleBuilder UseOptions(AzureServiceBusInboxIngressOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        return this;
    }
}
