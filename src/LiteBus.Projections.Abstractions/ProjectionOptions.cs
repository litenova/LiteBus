using System;

namespace LiteBus.Projections.Abstractions;

/// <summary>
///     Execution settings for projection transaction runners, including the optimistic
///     concurrency retry limit for stateful projections.
/// </summary>
public sealed record ProjectionOptions
{
    /// <summary>
    ///     The default maximum number of optimistic concurrency retries for a stateful projection.
    /// </summary>
    public const int DefaultMaxConcurrencyRetries = 5;

    /// <summary>
    ///     Maximum number of retries after a stateful projection meets a concurrency conflict.
    ///     Each retry reloads the current rows and re-runs the pure projection function.
    /// </summary>
    /// <value>
    ///     Default is <c>5</c> retries. Negative values are rejected by <see cref="Validate" />.
    /// </value>
    public int MaxConcurrencyRetries { get; init; } = DefaultMaxConcurrencyRetries;

    /// <summary>
    ///     Throws when <see cref="MaxConcurrencyRetries" /> is negative.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="MaxConcurrencyRetries" /> is negative.</exception>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegative(MaxConcurrencyRetries);
    }
}
