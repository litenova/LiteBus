using System;

namespace LiteBus.Projections.Abstractions;

/// <summary>
///     Configures projection execution behavior such as optimistic concurrency retry limits.
/// </summary>
public sealed record ProjectionOptions
{
    /// <summary>
    ///     The default maximum number of optimistic concurrency retries for a stateful projection.
    /// </summary>
    public const int DefaultMaxConcurrencyRetries = 5;

    /// <summary>
    ///     Gets the maximum number of retry attempts when a stateful projection encounters a concurrency conflict.
    /// </summary>
    public int MaxConcurrencyRetries { get; init; } = DefaultMaxConcurrencyRetries;

    /// <summary>
    ///     Validates the configured options.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <see cref="MaxConcurrencyRetries" /> is negative.</exception>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegative(MaxConcurrencyRetries);
    }
}
