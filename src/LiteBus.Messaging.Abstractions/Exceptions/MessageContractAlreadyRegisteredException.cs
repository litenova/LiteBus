using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Thrown when a message contract registration conflicts with an existing registration.
/// </summary>
[Serializable]
public sealed class MessageContractAlreadyRegisteredException : Exception
{
    /// <summary>
    ///     Creates the exception for a contract registration that conflicts with an existing registration.
    /// </summary>
    /// <param name="message">The message that names the conflicting registration.</param>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    public MessageContractAlreadyRegisteredException(string message)
        : base(message)
    {
    }
}
