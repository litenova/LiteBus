using System;
using LiteBus.Auditing.Abstractions;

namespace LiteBus.Auditing.Linking;

/// <summary>
///     How the audit link sweep background loop runs.
/// </summary>
/// <remarks>
///     The sweep links the staged records a crash left behind: the <see cref="AuditLink.AfterCommit" />
///     path links inline right after commit, and this loop covers what the crash interrupted. The defaults
///     link records staged over a minute ago every minute, well before verification reports a record left
///     unlinked past its own threshold, while leaving records an inline linker staged moments earlier for that
///     linker instead of contending with it.
/// </remarks>
public sealed class AuditLinkSweepHostOptions
{
    /// <summary>
    ///     Whether the sweep loop runs.
    /// </summary>
    /// <value><see langword="true" /> by default.</value>
    public bool Enabled { get; set; } = true;

    /// <summary>
    ///     The delay between sweep passes. Must be positive.
    /// </summary>
    /// <value>Default is 1 minute.</value>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    ///     How long a staged record waits before the sweep links it. Must not be negative.
    /// </summary>
    /// <value>Default is 1 minute.</value>
    public TimeSpan OlderThan { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    ///     Validates the sweep timing values before the background loop starts.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <see cref="Interval" /> is zero or negative, or <see cref="OlderThan" /> is negative.
    /// </exception>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(Interval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(OlderThan, TimeSpan.Zero);
    }
}
