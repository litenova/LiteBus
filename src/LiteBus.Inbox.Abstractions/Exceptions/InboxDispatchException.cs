using System;

namespace LiteBus.Inbox.Abstractions.Exceptions;

/// <summary>
///     Thrown when inbox dispatch or ingress cannot accept or route a message.
/// </summary>
public sealed class InboxDispatchException : Exception
{
    /// <summary>
    ///     Creates the exception for a dispatch or ingress failure to accept or route a message.
    /// </summary>
    /// <param name="message">The error message describing why dispatch or ingress could not accept or route the message.</param>
    public InboxDispatchException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Creates the exception for a dispatch or ingress failure to accept or route a message, preserving the
    ///     exception that caused the failure as the inner exception.
    /// </summary>
    /// <param name="message">The error message describing why dispatch or ingress could not accept or route the message.</param>
    /// <param name="innerException">The exception that caused the failure to accept or route the message.</param>
    public InboxDispatchException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
