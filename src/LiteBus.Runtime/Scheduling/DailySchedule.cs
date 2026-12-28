using System;
using LiteBus.Runtime.Abstractions.Scheduling;

namespace LiteBus.Runtime.Scheduling;

/// <summary>
///     A schedule that fires once a day at a fixed local time.
/// </summary>
internal sealed class DailySchedule : ISchedule
{
    private readonly TimeOnly _time;

    private readonly TimeZoneInfo _zone;

    public DailySchedule(TimeOnly time, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);

        _time = time;
        _zone = zone;
    }

    /// <inheritdoc />
    public DateTimeOffset? GetNextOccurrence(DateTimeOffset after)
    {
        var zonedDate = ScheduleDates.ToZonedDate(after, _zone);

        // Resolved instants move forward with the calendar date, so the first date whose instant follows the
        // supplied one is the next occurrence.
        for (var dayOffset = 0; ; dayOffset++)
        {
            var candidate = ScheduleDates.ResolveInstant(_zone, zonedDate.AddDays(dayOffset), _time);

            if (candidate > after)
            {
                return candidate;
            }
        }
    }
}
