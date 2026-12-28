using System;

namespace LiteBus.Runtime.Abstractions.Exceptions;

/// <summary>
///     Thrown when a LiteBus operation exceeds its configured time limit.
/// </summary>
public sealed class LiteBusTimeoutException : Exception
{
    /// <summary>
    ///     Creates a <see cref="LiteBusTimeoutException" /> with <paramref name="message" /> as its message.
    /// </summary>
    /// <param name="message">Text describing the operation that exceeded its time limit.</param>
    public LiteBusTimeoutException(string message)
        : base(message)
    {
    }
}
