using System;

namespace LiteBus.Inbox.Abstractions;

/// <summary>
///     Lifecycle, interval, and retention settings for the inbox retention cleanup background loop.
/// </summary>
public sealed class InboxCleanupHostOptions
{
    /// <summary>
    ///     Gets a value indicating whether retention cleanup is enabled.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool Enabled { get; set; } = true;

    /// <summary>
    ///     Gets the delay between cleanup passes.
    /// </summary>
    /// <value>
    ///     Default is one hour.
    /// </value>
    public TimeSpan Interval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    ///     Gets the retention duration after which completed inbox messages are deleted.
    /// </summary>
    /// <value>
    ///     Default is <see langword="null" />. When <see langword="null" />, the cleanup loop does not delete rows.
    /// </value>
    public TimeSpan? Retention { get; set; }

    /// <summary>
    ///     Validates cleanup timing values before the background loop starts.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <see cref="Interval" /> is zero or negative, or <see cref="Retention" /> is set to zero or negative.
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
