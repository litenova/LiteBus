using System;

namespace LiteBus.Transport.Amqp.Exceptions;

/// <summary>
///     Thrown when AMQP transport configuration or lifecycle state is invalid.
/// </summary>
public sealed class AmqpTransportConfigurationException : Exception
{
    /// <summary>
    ///     Creates an exception for invalid AMQP transport configuration or lifecycle state.
    /// </summary>
    /// <param name="message">Description of the invalid configuration or lifecycle state.</param>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    public AmqpTransportConfigurationException(string message)
        : base(message)
    {
    }
}
