using System;
using System.Threading;
using System.Threading.Tasks;
using Cronos;
using LiteBus.Runtime.Abstractions.Scheduling;

namespace LiteBus.Commands.Recurring.Schedules.Cron;

/// <summary>
///     A schedule that fires at the occurrences of a cron expression read in each tenant's zone.
/// </summary>
internal sealed class TenantCronSchedule : ITenantSchedule
{
    private readonly CronExpression _expression;

    private readonly Func<string, CancellationToken, ValueTask<TimeZoneInfo?>> _zoneOf;

    public TenantCronSchedule(
        CronExpression expression,
        Func<string, CancellationToken, ValueTask<TimeZoneInfo?>> zoneOf)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(zoneOf);

        _expression = expression;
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

        return _expression.GetNextOccurrence(after, zone);
    }
}
