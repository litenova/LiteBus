using System;
using LiteBus.Storage.EntityFrameworkCore;

namespace LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;

/// <summary>
///     Configures the Entity Framework Core recurring command lease and occurrence stores.
/// </summary>
public sealed class EntityFrameworkCoreRecurringLeaseOptions
{
    /// <summary>
    ///     Database schema name that contains the recurring lease and occurrence tables.
    /// </summary>
    /// <value>
    ///     When <see langword="null" /> or whitespace, no explicit schema is configured in the model so each provider
    ///     uses its default schema.
    /// </value>
    public string? SchemaName { get; set; }

    /// <summary>
    ///     Table name that stores recurring single-flight leases.
    /// </summary>
    /// <value>
    ///     Default is <c>litebus_recurring_leases</c>. Must be non-blank.
    /// </value>
    public string TableName { get; set; } = "litebus_recurring_leases";

    /// <summary>
    ///     Table name that stores recorded recurring occurrences.
    /// </summary>
    /// <value>
    ///     Default is <c>litebus_recurring_occurrences</c>. Must be non-blank.
    /// </value>
    public string OccurrenceTableName { get; set; } = "litebus_recurring_occurrences";

    /// <summary>
    ///     Duration one acquisition holds the lease before it must be renewed.
    /// </summary>
    /// <value>
    ///     The default is 30 seconds. Must be positive.
    /// </value>
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     Interval at which a held lease is renewed while its handle is alive.
    /// </summary>
    /// <value>
    ///     The default is <see langword="null" />, which renews every third of <see cref="LeaseDuration" />.
    /// </value>
    public TimeSpan? RenewInterval { get; set; }

    /// <summary>
    ///     Effective renewal interval used by the background renewal loop.
    /// </summary>
    /// <value>
    ///     <see cref="RenewInterval" /> when set; otherwise one third of <see cref="LeaseDuration" />.
    /// </value>
    public TimeSpan EffectiveRenewInterval => RenewInterval ?? TimeSpan.FromTicks(LeaseDuration.Ticks / 3);

    /// <summary>
    ///     Optional storage provider override that replaces provider detection from the <c>DbContext</c>.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default, which detects the provider from the <c>DbContext</c>.
    /// </value>
    public EfCoreStorageProvider? Provider { get; set; }

    /// <summary>
    ///     Checks table names and lease timing values before the lease or store is used.
    /// </summary>
    /// <exception cref="ArgumentException">
    ///     <see cref="TableName" /> or <see cref="OccurrenceTableName" /> is null, empty, or whitespace.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <see cref="LeaseDuration" /> or the effective renewal interval is zero or negative, or
    ///     <see cref="RenewInterval" /> is set at or above <see cref="LeaseDuration" />.
    /// </exception>
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(TableName);
        ArgumentException.ThrowIfNullOrWhiteSpace(OccurrenceTableName);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(LeaseDuration.Ticks);

        if (RenewInterval.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(RenewInterval.Value.Ticks);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(RenewInterval.Value.Ticks, LeaseDuration.Ticks, nameof(RenewInterval));
        }
        else
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(EffectiveRenewInterval.Ticks, nameof(LeaseDuration));
        }
    }
}
