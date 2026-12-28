using System;
using LiteBus.Runtime.Abstractions.Scheduling;

namespace LiteBus.Runtime.Scheduling;

/// <summary>
///     A schedule that fires once per interval after the current time.
/// </summary>
internal sealed class IntervalSchedule : ISchedule
{
    private readonly TimeSpan _interval;

    public IntervalSchedule(TimeSpan interval)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(interval.Ticks);

        _interval = interval;
    }

    /// <inheritdoc />
    public DateTimeOffset? GetNextOccurrence(DateTimeOffset after)
    {
        return after.Add(_interval);
    }
}
