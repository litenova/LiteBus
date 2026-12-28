using System;

namespace LiteBus.Inbox.Ingress;

/// <summary>
///     Controls runtime timing for the transport inbox ingress background service.
/// </summary>
public sealed class TransportInboxIngressHostOptions
{
    /// <summary>
    ///     Minimum delay between consumer restart attempts when no retry interval is configured.
    /// </summary>
    /// <value>
    ///     One second. The consumer waits at least this long between restarts so a zero
    ///     <see cref="RetryPollInterval" /> cannot turn a persistent failure into a hot restart loop.
    /// </value>
    public static TimeSpan MinimumRestartDelay { get; } = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     Whether the hosted ingress consumer loop is enabled.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool Enabled { get; set; } = true;

    /// <summary>
    ///     Delay between consumer restart attempts after startup or connection failure.
    /// </summary>
    /// <value>
    ///     Default is five seconds. Zero keeps validation passing but still waits
    ///     <see cref="MinimumRestartDelay" /> between restarts.
    /// </value>
    public TimeSpan RetryPollInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     Validates ingress retry timing before the consumer loop starts.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="RetryPollInterval" /> is less than <see cref="TimeSpan.Zero" />.</exception>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(RetryPollInterval, TimeSpan.Zero);
    }
}
