using System;

namespace LiteBus.Inbox.Ingress.Amqp.Exceptions;

/// <summary>
///     Thrown when AMQP inbox ingress is misconfigured or required services are missing.
/// </summary>
public sealed class AmqpInboxIngressConfigurationException : Exception
{
    /// <summary>
    ///     Creates the exception for a misconfigured AMQP inbox ingress setup.
    /// </summary>
    /// <param name="message">The configuration error message.</param>
    public AmqpInboxIngressConfigurationException(string message)
        : base(message)
    {
    }
}
