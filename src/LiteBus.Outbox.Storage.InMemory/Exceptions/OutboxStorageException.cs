using System;

namespace LiteBus.Outbox.Storage.InMemory.Exceptions;

/// <summary>
///     Thrown when the in-memory outbox store rejects an operation.
/// </summary>
public sealed class OutboxStorageException : Exception
{
    /// <summary>
    ///     Creates the exception for a rejected in-memory outbox operation.
    /// </summary>
    /// <param name="message">Description of the rejected outbox operation.</param>
    public OutboxStorageException(string message)
        : base(message)
    {
    }
}
