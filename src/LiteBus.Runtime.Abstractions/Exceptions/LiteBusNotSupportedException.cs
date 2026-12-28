using System;

namespace LiteBus.Runtime.Abstractions.Exceptions;

/// <summary>
///     Thrown when a requested LiteBus operation is not supported in the current environment or configuration.
/// </summary>
public sealed class LiteBusNotSupportedException : Exception
{
    /// <summary>
    ///     Creates a <see cref="LiteBusNotSupportedException" /> with <paramref name="message" /> as its message.
    /// </summary>
    /// <param name="message">Text describing the unsupported operation.</param>
    public LiteBusNotSupportedException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Creates a <see cref="LiteBusNotSupportedException" /> with <paramref name="message" /> and
    ///     <paramref name="innerException" /> as its cause.
    /// </summary>
    /// <param name="message">Text describing the unsupported operation.</param>
    /// <param name="innerException">The underlying exception that caused the failure.</param>
    public LiteBusNotSupportedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
