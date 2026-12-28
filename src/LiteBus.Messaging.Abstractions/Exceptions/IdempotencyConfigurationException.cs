using System;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Thrown when a message declares idempotency but its key cannot be resolved: the selector produced a blank key,
///     or the message declares a context-supplied key and no stage supplied one.
/// </summary>
/// <remarks>
///     A blank key or a missing context-supplied key is a configuration error, not a message failure. The exception
///     propagates unchanged instead of reaching error handlers. See
///     <see cref="MediationExceptionFilters.IsRecoverableMediationException" />.
/// </remarks>
public sealed class IdempotencyConfigurationException : LiteBusConfigurationException
{
    /// <summary>
    ///     Creates the exception with the configuration error message.
    /// </summary>
    /// <param name="message">The message that names the unresolvable idempotency key.</param>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    public IdempotencyConfigurationException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Creates the exception with the configuration error message and the causing exception.
    /// </summary>
    /// <param name="message">The message that names the unresolvable idempotency key.</param>
    /// <param name="innerException">The exception that caused this configuration failure.</param>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    public IdempotencyConfigurationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
