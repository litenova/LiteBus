using System;

namespace LiteBus.Runtime.Abstractions.Exceptions;

/// <summary>
///     Thrown when LiteBus module registration or runtime composition is invalid.
/// </summary>
/// <remarks>
///     Catch this type to handle every composition failure. Derived types name the failure kind, so a host can
///     handle one category without catching the others. Throw a derived type from new code; use this type only
///     when no derived type fits.
/// </remarks>
public class LiteBusConfigurationException : Exception
{
    /// <summary>
    ///     Creates a <see cref="LiteBusConfigurationException" /> with <paramref name="message" /> as its message.
    /// </summary>
    /// <param name="message">Text describing the composition fault.</param>
    public LiteBusConfigurationException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Creates a <see cref="LiteBusConfigurationException" /> with <paramref name="message" /> and
    ///     <paramref name="innerException" /> as its cause.
    /// </summary>
    /// <param name="message">Text describing the composition fault.</param>
    /// <param name="innerException">The underlying exception that caused the fault.</param>
    public LiteBusConfigurationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
