using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Thrown when code reads <see cref="AmbientExecutionContext.Current" /> with no ambient context set.
/// </summary>
/// <remarks>
///     This happens when a handler runs outside mediation, or the ambient context was cleared before the read.
/// </remarks>
public sealed class NoExecutionContextException : Exception
{
    /// <summary>
    ///     Creates the exception with the default message that no execution context is set.
    /// </summary>
    public NoExecutionContextException()
        : base("No execution context is set")
    {
    }
}
