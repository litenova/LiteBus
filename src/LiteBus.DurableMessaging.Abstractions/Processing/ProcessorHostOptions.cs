using System;

namespace LiteBus.Messaging.Abstractions.Processing;

/// <summary>
///     Controls shared durable processor background service lifecycle and polling behavior.
/// </summary>
public class ProcessorHostOptions
{
    /// <summary>
    ///     Gets a value indicating whether the processor is active.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool Enabled { get; set; } = true;

    /// <summary>
    ///     Gets the delay between poll cycles when the previous batch was empty or partial.
    /// </summary>
    /// <value>
    ///     Default is one second.
    /// </value>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     Gets the delay after host start before the first poll cycle.
    /// </summary>
    /// <value>
    ///     Default is <see cref="TimeSpan.Zero" />, so the first poll runs without a startup delay.
    /// </value>
    public TimeSpan StartupDelay { get; set; } = TimeSpan.Zero;

    /// <summary>
    ///     Gets a value indicating whether the poll delay is skipped after a full batch.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool UseAdaptivePolling { get; set; } = true;

    /// <summary>
    ///     Validates timing values before the background processor starts.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <see cref="PollInterval" /> or <see cref="StartupDelay" /> is negative.
    /// </exception>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(PollInterval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(StartupDelay, TimeSpan.Zero);
    }
}
