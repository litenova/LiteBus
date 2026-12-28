using System;

namespace LiteBus.Inbox.Ingress.Amqp;

/// <summary>
///     Ingress options and consumer switch for services registered by <see cref="AmqpInboxIngressModule" />.
/// </summary>
/// <example>
///     Register AMQP ingress for payment commands:
///     <code>
///         inbox.UseAmqpIngress(builder =&gt; builder.UseOptions(new AmqpInboxIngressOptions
///         {
///             QueueName = "payments.place-payment"
///         }));
///     </code>
/// </example>
public sealed class AmqpInboxIngressModuleBuilder
{
    /// <summary>
    ///     Ingress options registered for the AMQP consumer.
    /// </summary>
    /// <value>
    ///     A new <see cref="AmqpInboxIngressOptions" /> instance until <see cref="UseOptions(AmqpInboxIngressOptions)" /> replaces it.
    /// </value>
    public AmqpInboxIngressOptions Options { get; private set; } = new();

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
    ///     Disables registration of the AMQP ingress consumer background service.
    /// </summary>
    /// <returns>The current builder.</returns>
    public AmqpInboxIngressModuleBuilder DisableIngressConsumer()
    {
        EnableIngressConsumer = false;
        return this;
    }

    /// <summary>
    ///     Replaces the AMQP inbox ingress options.
    /// </summary>
    /// <param name="options">The broker connection and queue settings.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public AmqpInboxIngressModuleBuilder UseOptions(AmqpInboxIngressOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        return this;
    }
}
