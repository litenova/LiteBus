using System;

namespace LiteBus.Inbox.Abstractions.Exceptions;

/// <summary>
///     Thrown when transport inbox ingress cannot map, authorize, or accept a broker delivery.
/// </summary>
public sealed class InboxIngressException : Exception
{
    /// <summary>
    ///     Creates the exception for a transport ingress failure to map, authorize, or accept a broker delivery.
    /// </summary>
    /// <param name="message">The error message describing why ingress could not map, authorize, or accept the delivery.</param>
    public InboxIngressException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Creates the exception for a transport ingress failure to map, authorize, or accept a broker delivery,
    ///     preserving the exception that caused the failure as the inner exception.
    /// </summary>
    /// <param name="message">The error message describing why ingress could not map, authorize, or accept the delivery.</param>
    /// <param name="innerException">The exception that caused the failure to map, authorize, or accept the delivery.</param>
    public InboxIngressException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
