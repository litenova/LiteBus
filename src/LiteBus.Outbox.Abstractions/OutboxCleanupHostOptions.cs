using System;

namespace LiteBus.Outbox.Abstractions;

/// <summary>
///     Controls the outbox retention cleanup background loop.
/// </summary>
public sealed class OutboxCleanupHostOptions
{
    /// <summary>
    ///     Gets a value indicating whether retention cleanup is enabled.
    /// </summary>
    /// <value>
    ///     Default is <see langword="true" />.
    /// </value>
    public bool Enabled { get; set; } = true;

    /// <summary>
    ///     Gets the delay between cleanup passes.
    /// </summary>
    /// <value>
    ///     Default is one hour. Must be greater than zero.
    /// </value>
    public TimeSpan Interval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    ///     Gets the retention period for completed outbox messages before deletion.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default, which disables deletion. When set, must be greater than zero.
    /// </value>
    public TimeSpan? Retention { get; set; }

    /// <summary>
    ///     Validates cleanup timing values before the background loop starts.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <see cref="Interval" /> is less than or equal to zero, or <see cref="Retention" /> is set to a value less
    ///     than or equal to zero.
    /// </exception>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(Interval, TimeSpan.Zero);

        if (Retention is { } retention)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(retention, TimeSpan.Zero);
        }
    }
}
