using System;

namespace LiteBus.Testing.Projections;

/// <summary>
///     Thrown when a projection assertion helper observes behavior that violates the projection contract.
/// </summary>
public sealed class ProjectionAssertionException : Exception
{
    /// <summary>
    ///     Creates an assertion exception with <paramref name="message" /> describing the violated projection contract.
    /// </summary>
    /// <param name="message">The message describing the violated projection contract.</param>
    public ProjectionAssertionException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Creates an assertion exception with <paramref name="message" /> and the causing <paramref name="innerException" />.
    /// </summary>
    /// <param name="message">The message describing the violated projection contract.</param>
    /// <param name="innerException">The exception that caused the failure.</param>
    public ProjectionAssertionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
