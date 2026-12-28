using System;

namespace LiteBus.Saga.Extensions.OpenTelemetry;

/// <summary>
///     Configures how long a saga instance may stay held or running before the stuck-instances probe reports it.
/// </summary>
public sealed class SagaStuckInstancesOptions
{
    private static readonly TimeSpan DefaultHeldAge = TimeSpan.FromHours(1);

    private static readonly TimeSpan DefaultRunningAge = TimeSpan.FromHours(24);

    private const int DefaultTake = 100;

    private TimeSpan _heldAge = DefaultHeldAge;

    private TimeSpan _runningAge = DefaultRunningAge;

    private int _take = DefaultTake;

    /// <summary>
    ///     Maximum held age before a held saga instance is reported.
    /// </summary>
    /// <value>Default is one hour. Negative values are rejected.</value>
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
    ///     Maximum running age before a running saga instance is reported.
    /// </summary>
    /// <value>Default is 24 hours. Negative values are rejected.</value>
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
    ///     Maximum held and running rows each probe query reads.
    /// </summary>
    /// <value>The per-status row limit. Default is 100 rows. Values less than or equal to zero are rejected.</value>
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
