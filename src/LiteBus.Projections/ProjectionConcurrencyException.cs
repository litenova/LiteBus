using System;

namespace LiteBus.Projections;

/// <summary>
///     Thrown when a projection transaction fails with an optimistic concurrency conflict after exhausting retries.
/// </summary>
public sealed class ProjectionConcurrencyException : Exception
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ProjectionConcurrencyException" /> class.
    /// </summary>
    /// <param name="projectionName">The stable projection name whose transaction conflicted.</param>
    public ProjectionConcurrencyException(string projectionName)
        : base($"Projection '{projectionName}' encountered an optimistic concurrency conflict while applying an event.")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);

        this.ProjectionName = projectionName;
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="ProjectionConcurrencyException" /> class.
    /// </summary>
    /// <param name="projectionName">The stable projection name whose transaction conflicted.</param>
    /// <param name="innerException">The exception that caused this conflict.</param>
    public ProjectionConcurrencyException(string projectionName, Exception innerException)
        : base($"Projection '{projectionName}' encountered an optimistic concurrency conflict while applying an event.", innerException)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);
        ArgumentNullException.ThrowIfNull(innerException);

        this.ProjectionName = projectionName;
    }

    /// <summary>
    ///     Gets the stable projection name whose transaction conflicted.
    /// </summary>
    /// <value>The projection name used for deduplication and diagnostics.</value>
    public string ProjectionName { get; }
}
