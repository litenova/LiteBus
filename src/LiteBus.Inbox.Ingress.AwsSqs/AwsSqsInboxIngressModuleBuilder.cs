using System;

namespace LiteBus.Inbox.Ingress.AwsSqs;

/// <summary>
///     Ingress options and consumer switch for services registered by <see cref="AwsSqsInboxIngressModule" />.
/// </summary>
/// <example>
///     Register AWS SQS ingress for payment commands:
///     <code>
///         inbox.UseAwsSqsIngress(builder =&gt; builder.UseOptions(new AwsSqsInboxIngressOptions
///         {
///             Destination = "https://sqs.eu-west-1.amazonaws.com/123456789012/payments-place-payment"
///         }));
///     </code>
/// </example>
public sealed class AwsSqsInboxIngressModuleBuilder
{
    /// <summary>
    ///     Ingress options registered for the SQS consumer.
    /// </summary>
    /// <value>
    ///     Unset until <see cref="UseOptions(AwsSqsInboxIngressOptions)" /> supplies options. The module fails to build while unset.
    /// </value>
    public AwsSqsInboxIngressOptions Options { get; private set; } = null!;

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
    ///     Disables registration of the SQS ingress consumer background service.
    /// </summary>
    /// <returns>The current builder.</returns>
    public AwsSqsInboxIngressModuleBuilder DisableIngressConsumer()
    {
        EnableIngressConsumer = false;
        return this;
    }

    /// <summary>
    ///     Replaces the AWS SQS inbox ingress options.
    /// </summary>
    /// <param name="options">The connection and queue settings.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public AwsSqsInboxIngressModuleBuilder UseOptions(AwsSqsInboxIngressOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        return this;
    }
}
