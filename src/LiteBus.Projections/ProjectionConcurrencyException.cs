using System;

namespace LiteBus.Projections;

/// <summary>
///     Raised when a projection transaction fails with an optimistic concurrency conflict after exhausting retries.
/// </summary>
public sealed class ProjectionConcurrencyException : Exception
{
    /// <summary>
    ///     Creates the exception for a projection whose transaction conflicted after retries.
    /// </summary>
    /// <param name="projectionName">The stable projection name whose transaction conflicted.</param>
    /// <exception cref="ArgumentException"><paramref name="projectionName" /> is blank.</exception>
    public ProjectionConcurrencyException(string projectionName)
        : base($"Projection '{projectionName}' encountered an optimistic concurrency conflict while applying an event.")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);

        ProjectionName = projectionName;
    }

    /// <summary>
    ///     Creates the exception for a projection whose transaction conflicted after retries,
    ///     wrapping the storage failure that caused the conflict.
    /// </summary>
    /// <param name="projectionName">The stable projection name whose transaction conflicted.</param>
    /// <param name="innerException">The exception that caused this conflict.</param>
    /// <exception cref="ArgumentException"><paramref name="projectionName" /> is blank.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="innerException" /> is <see langword="null" />.</exception>
    public ProjectionConcurrencyException(string projectionName, Exception innerException)
        : base($"Projection '{projectionName}' encountered an optimistic concurrency conflict while applying an event.", innerException)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);
        ArgumentNullException.ThrowIfNull(innerException);

        ProjectionName = projectionName;
    }

    /// <summary>
    ///     Stable projection name whose transaction conflicted.
    /// </summary>
    /// <value>The projection name used for deduplication and diagnostics.</value>
    public string ProjectionName { get; }
}
