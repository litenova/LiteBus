using System;
using Cronos;
using LiteBus.Runtime.Abstractions.Scheduling;

namespace LiteBus.Commands.Recurring.Schedules.Cron;

/// <summary>
///     A schedule that fires at the occurrences of a cron expression read in one zone.
/// </summary>
internal sealed class CronSchedule : ISchedule
{
    private readonly CronExpression _expression;

    private readonly TimeZoneInfo _zone;

    public CronSchedule(CronExpression expression, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(zone);

        _expression = expression;
        _zone = zone;
    }

    /// <inheritdoc />
    public DateTimeOffset? GetNextOccurrence(DateTimeOffset after)
    {
        return _expression.GetNextOccurrence(after, _zone);
    }
}
