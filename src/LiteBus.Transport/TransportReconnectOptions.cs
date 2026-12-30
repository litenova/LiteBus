using System;

namespace LiteBus.Transport;

/// <summary>
///     Configures automatic reconnect behavior shared by transport adapters.
/// </summary>
public sealed record TransportReconnectOptions
{
    /// <summary>
    ///     Whether the client automatically recovers dropped connections.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool AutomaticRecoveryEnabled { get; init; } = true;

    /// <summary>
    ///     Interval between network recovery attempts.
    /// </summary>
    /// <value>
    ///     Default is 5 seconds.
    /// </value>
    public TimeSpan RecoveryInterval { get; init; } = TimeSpan.FromSeconds(5);
}
