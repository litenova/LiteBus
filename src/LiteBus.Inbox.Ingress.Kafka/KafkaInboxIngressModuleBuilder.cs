using System;
using LiteBus.Inbox.Ingress;

namespace LiteBus.Inbox.Ingress.Kafka;

/// <summary>
///     Configures Kafka inbox ingress services for <see cref="KafkaInboxIngressModule" />.
/// </summary>
/// <example>
///     Configure Kafka ingress for order events:
///     <code>
///         builder.UseOptions(new KafkaInboxIngressOptions { Destination = "orders.inbox" });
///     </code>
/// </example>
public sealed class KafkaInboxIngressModuleBuilder
{
    /// <summary>
    ///     Gets the ingress options registered for the Kafka consumer.
    /// </summary>
    /// <value>
    ///     Set by <c>UseOptions</c>. Module build fails when no value was set.
    /// </value>
    public KafkaInboxIngressOptions Options { get; private set; } = null!;

    /// <summary>
    ///     Gets the options for the ingress background loop.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="TransportInboxIngressHostOptions" /> instance.
    /// </value>
    public TransportInboxIngressHostOptions HostOptions { get; private set; } = new();

    /// <summary>
    ///     Gets a value indicating whether <see cref="TransportInboxIngressConsumer" /> is registered.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default. Set to <see langword="false" /> through
    ///     <see cref="DisableIngressConsumer" /> to register handlers without the background consumer loop.
    /// </value>
    public bool EnableIngressConsumer { get; private set; } = true;

    /// <summary>
    ///     Disables registration of the Kafka ingress consumer background service.
    /// </summary>
    /// <returns>The current builder.</returns>
    public KafkaInboxIngressModuleBuilder DisableIngressConsumer()
    {
        EnableIngressConsumer = false;
        return this;
    }

    /// <summary>
    ///     Configures the Kafka inbox ingress host options.
    /// </summary>
    /// <param name="configure">Configures <see cref="HostOptions" />.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="configure" /> is <see langword="null" />.</exception>
    public KafkaInboxIngressModuleBuilder ConfigureHost(Action<TransportInboxIngressHostOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(HostOptions);
        return this;
    }

    /// <summary>
    ///     Sets the Kafka ingress options used at module build.
    /// </summary>
    /// <param name="options">The destination, requeue behavior, and safety settings for Kafka ingress.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public KafkaInboxIngressModuleBuilder UseOptions(KafkaInboxIngressOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        return this;
    }
}
