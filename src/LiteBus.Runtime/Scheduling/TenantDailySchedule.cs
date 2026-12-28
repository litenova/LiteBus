using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions.Scheduling;

namespace LiteBus.Runtime.Scheduling;

/// <summary>
///     A schedule that fires once a day at a fixed local time read in each tenant's zone.
/// </summary>
internal sealed class TenantDailySchedule : ITenantSchedule
{
    private readonly TimeOnly _time;

    private readonly Func<string, CancellationToken, ValueTask<TimeZoneInfo?>> _zoneOf;

    public TenantDailySchedule(TimeOnly time, Func<string, CancellationToken, ValueTask<TimeZoneInfo?>> zoneOf)
    {
        ArgumentNullException.ThrowIfNull(zoneOf);

        _time = time;
        _zoneOf = zoneOf;
    }

    /// <inheritdoc />
    public async ValueTask<DateTimeOffset?> GetNextOccurrenceAsync(
        string tenantId,
        DateTimeOffset after,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);

        var resolved = await _zoneOf(tenantId, cancellationToken).ConfigureAwait(false);
        var zone = resolved ?? TimeZoneInfo.Utc;
        var zonedDate = ScheduleDates.ToZonedDate(after, zone);

        // Resolved instants move forward with the calendar date, so the first date whose instant follows the
        // supplied one is the next occurrence.
        for (var dayOffset = 0; ; dayOffset++)
        {
            var candidate = ScheduleDates.ResolveInstant(zone, zonedDate.AddDays(dayOffset), _time);

            if (candidate > after)
            {
                return candidate;
            }
        }
    }
}
