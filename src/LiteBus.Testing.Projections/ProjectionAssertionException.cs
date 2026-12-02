using System;

namespace LiteBus.Testing.Projections;

/// <summary>
///     Thrown when a projection assertion helper observes behavior that violates the projection contract.
/// </summary>
public sealed class ProjectionAssertionException : Exception
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ProjectionAssertionException" /> class.
    /// </summary>
    /// <param name="message">The assertion failure message.</param>
    public ProjectionAssertionException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="ProjectionAssertionException" /> class.
    /// </summary>
    /// <param name="message">The assertion failure message.</param>
    /// <param name="innerException">The exception that caused this failure.</param>
    public ProjectionAssertionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
