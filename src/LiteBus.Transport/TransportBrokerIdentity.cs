using System;

namespace LiteBus.Transport;

/// <summary>
///     Holds the stable broker name recorded as a dimension on transport metrics.
/// </summary>
public sealed class TransportBrokerIdentity
{
    /// <summary>
    ///     Creates a broker identity from a stable broker name.
    /// </summary>
    /// <param name="broker">Stable broker name recorded on transport metrics.</param>
    /// <exception cref="ArgumentNullException"><paramref name="broker" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException"><paramref name="broker" /> is empty or whitespace.</exception>
    public TransportBrokerIdentity(string broker)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(broker);
        Broker = broker;
    }

    /// <summary>
    ///     Stable broker name recorded on transport metrics.
    /// </summary>
    /// <value>
    ///     The broker name as supplied to the constructor, such as <c>amqp</c> or <c>kafka</c>.
    /// </value>
    public string Broker { get; }
}
