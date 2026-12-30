using System;

namespace LiteBus.Runtime.Abstractions.Exceptions;

/// <summary>
///     Thrown when durable messaging is enabled without the storage, dispatch, or processor registration it needs, or against a schema it cannot use.
/// </summary>
/// <remarks>
///     Raised instead of composing silently with a missing store, dispatcher, or host loop. Schema drift uses
///     the same exception because the fix is the same kind of change: register what is missing or migrate what
///     is stored.
/// </remarks>
public sealed class DurableStorageConfigurationException : LiteBusConfigurationException
{
    /// <summary>
    ///     Creates a <see cref="DurableStorageConfigurationException" /> with <paramref name="message" /> as its message.
    /// </summary>
    /// <param name="message">Text describing the missing registration or unusable schema.</param>
    public DurableStorageConfigurationException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Creates a <see cref="DurableStorageConfigurationException" /> with <paramref name="message" /> and
    ///     <paramref name="innerException" /> as its cause.
    /// </summary>
    /// <param name="message">Text describing the missing registration or unusable schema.</param>
    /// <param name="innerException">The underlying exception that caused the fault.</param>
    public DurableStorageConfigurationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
