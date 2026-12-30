using System;

namespace LiteBus.Inbox.Abstractions.Exceptions;

/// <summary>
///     Thrown when an inbox store rejects an accept or persistence operation.
/// </summary>
public sealed class InboxStorageException : Exception
{
    /// <summary>
    ///     Creates the exception for a store-rejected inbox accept or persistence operation.
    /// </summary>
    /// <param name="message">The error message describing why the store rejected the accept or persistence operation.</param>
    public InboxStorageException(string message)
        : base(message)
    {
    }
}
