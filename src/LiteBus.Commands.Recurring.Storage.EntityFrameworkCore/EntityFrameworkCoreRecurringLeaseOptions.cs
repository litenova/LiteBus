using System;
using LiteBus.Storage.EntityFrameworkCore;

namespace LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;

/// <summary>
///     Configures the Entity Framework Core recurring command lease and occurrence stores.
/// </summary>
public sealed class EntityFrameworkCoreRecurringLeaseOptions
{
    /// <summary>
    ///     Gets or sets the optional database schema name containing the recurring lease and occurrence tables.
    /// </summary>
    /// <value>
    ///     When <see langword="null" /> or whitespace, no explicit schema is configured in the model so each provider
    ///     uses its default schema.
    /// </value>
    public string? SchemaName { get; set; }

    /// <summary>
    ///     Gets or sets the table name that stores recurring single-flight leases.
    /// </summary>
    public string TableName { get; set; } = "litebus_recurring_leases";

    /// <summary>
    ///     Gets or sets the table name that stores recorded recurring occurrences.
    /// </summary>
    public string OccurrenceTableName { get; set; } = "litebus_recurring_occurrences";

    /// <summary>
    ///     Gets or sets how long one acquisition holds the lease before it must be renewed.
    /// </summary>
    /// <value>
    ///     The default is 30 seconds. Must be positive.
    /// </value>
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     Gets or sets how often a held lease is renewed while its handle is alive.
    /// </summary>
    /// <value>
    ///     The default is <see langword="null" />, which renews every third of <see cref="LeaseDuration" />.
    /// </value>
    public TimeSpan? RenewInterval { get; set; }

    /// <summary>
    ///     Gets the effective renewal interval used by the background renewal loop.
    /// </summary>
    public TimeSpan EffectiveRenewInterval => RenewInterval ?? TimeSpan.FromTicks(LeaseDuration.Ticks / 3);

    /// <summary>
    ///     Gets or sets an optional storage provider override.
    /// </summary>
    public EfCoreStorageProvider? Provider { get; set; }

    /// <summary>
    ///     Validates the configured table names and lease timing values before use.
    /// </summary>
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
