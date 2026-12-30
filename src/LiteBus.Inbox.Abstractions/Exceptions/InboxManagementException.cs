using System;

namespace LiteBus.Inbox.Abstractions;

/// <summary>
///     Thrown when an inbox management operation violates operator safety rules.
/// </summary>
public sealed class InboxManagementException : Exception
{
    /// <summary>
    ///     Creates the exception for a rejected inbox management operation.
    /// </summary>
    /// <param name="message">The error message explaining why the management operation was rejected.</param>
    public InboxManagementException(string message)
        : base(message)
    {
    }
}
