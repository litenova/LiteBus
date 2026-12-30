using System;

namespace LiteBus.Messaging.Abstractions.DurableMessaging;

/// <summary>
///     Thrown when a durable writer rejects a duplicate idempotency key or message identifier under
///     <see cref="IdempotencyConflictMode.Strict" />.
/// </summary>
public sealed class IdempotencyConflictException : Exception
{
    /// <summary>
    ///     Creates the exception for a duplicate idempotency key or message identifier rejected under strict
    ///     conflict handling.
    /// </summary>
    /// <param name="message">The error message describing the conflicting key or identifier.</param>
    public IdempotencyConflictException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Creates the exception for a duplicate idempotency key or message identifier rejected under strict
    ///     conflict handling, preserving the conflict-detecting exception as the inner exception.
    /// </summary>
    /// <param name="message">The error message describing the conflicting key or identifier.</param>
    /// <param name="innerException">The exception that detected the conflict.</param>
    public IdempotencyConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
