using System;

namespace LiteBus.Transport.AwsSqs.Exceptions;

/// <summary>
///     Thrown when AWS SQS transport configuration or client state is invalid.
/// </summary>
public sealed class AwsSqsTransportConfigurationException : Exception
{
    /// <summary>
    ///     Creates an exception for invalid AWS SQS transport configuration or client state.
    /// </summary>
    /// <param name="message">Description of the invalid configuration or client state.</param>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    public AwsSqsTransportConfigurationException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Creates an exception for invalid AWS SQS transport configuration or client state with an inner exception.
    /// </summary>
    /// <param name="message">Description of the invalid configuration or client state.</param>
    /// <param name="innerException">Exception that caused this configuration failure.</param>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    public AwsSqsTransportConfigurationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
