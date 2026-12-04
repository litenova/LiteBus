using System;

namespace LiteBus.Saga.Extensions.OpenTelemetry;

/// <summary>
///     Configures how long a saga instance may stay held or running before the stuck-instances probe reports it.
/// </summary>
public sealed class SagaStuckInstancesOptions
{
    /// <summary>
    ///     The default age after which a held saga instance is reported.
    /// </summary>
    private static readonly TimeSpan DefaultHeldAge = TimeSpan.FromHours(1);

    /// <summary>
    ///     The default age after which a running saga instance is reported.
    /// </summary>
    private static readonly TimeSpan DefaultRunningAge = TimeSpan.FromHours(24);

    /// <summary>
    ///     The default maximum number of held and running rows each probe query reads.
    /// </summary>
    private const int DefaultTake = 100;

    /// <summary>
    ///     How long a held saga instance may wait for its wakeup before the probe reports it.
    /// </summary>
    private TimeSpan _heldAge = DefaultHeldAge;

    /// <summary>
    ///     How long a running saga instance may go without progress before the probe reports it.
    /// </summary>
    private TimeSpan _runningAge = DefaultRunningAge;

    /// <summary>
    ///     How many held and running rows each probe query reads.
    /// </summary>
    private int _take = DefaultTake;

    /// <summary>
    ///     Gets or sets how long a held saga instance may wait for its wakeup before the probe reports it.
    /// </summary>
    /// <value>The maximum held age. Defaults to one hour.</value>
    public TimeSpan HeldAge
    {
        get => _heldAge;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value.Ticks);
            _heldAge = value;
        }
    }

    /// <summary>
    ///     Gets or sets how long a running saga instance may go without progress before the probe reports it.
    /// </summary>
    /// <value>The maximum running age. Defaults to 24 hours.</value>
    public TimeSpan RunningAge
    {
        get => _runningAge;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value.Ticks);
            _runningAge = value;
        }
    }

    /// <summary>
    ///     Gets or sets the maximum number of held rows and running rows each probe query reads.
    /// </summary>
    /// <value>The per-status row limit. Defaults to 100.</value>
    public int Take
    {
        get => _take;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, 0);
            _take = value;
        }
    }
}
