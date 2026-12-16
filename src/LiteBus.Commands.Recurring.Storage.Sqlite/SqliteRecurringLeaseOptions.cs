using System;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Options for the SQLite recurring lease and occurrence tables, schema bootstrap, and lease timing.
/// </summary>
/// <remarks>
///     <para>
///         <see cref="LeaseDuration" /> bounds how long a crashed holder blocks the loop: renewals stop with the process,
///         so the row becomes takeable once <c>expires_at</c> passes. <see cref="RenewInterval" /> controls how often a
///         live holder pushes that deadline forward. Keep the renewal interval well below the lease duration (the default
///         is one third), or a slow renewal lets another instance take the lease while the pass is still running.
///     </para>
/// </remarks>
public sealed record SqliteRecurringLeaseOptions : SqliteSchemaStoreOptions, ISqliteStoreTableOptions
{
    /// <summary>
    ///     Gets the recurring leases table name.
    /// </summary>
    public string TableName { get; init; } = "litebus_recurring_leases";

    /// <summary>
    ///     Gets the recurring occurrences table name.
    /// </summary>
    public string OccurrenceTableName { get; init; } = "litebus_recurring_occurrences";

    /// <summary>
    ///     Gets a value indicating whether schema creation runs during host startup.
    /// </summary>
    public bool EnsureSchemaCreationOnStartup { get; init; } = true;

    /// <summary>
    ///     Gets a value indicating whether schema validation runs during host startup.
    /// </summary>
    public bool ValidateSchemaCreationOnStartup { get; init; }

    /// <summary>
    ///     Gets how long one acquisition holds the lease before it must be renewed.
    /// </summary>
    /// <value>
    ///     The default is 30 seconds. Must be positive.
    /// </value>
    public TimeSpan LeaseDuration { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     Gets how often a held lease is renewed while its handle is alive.
    /// </summary>
    /// <value>
    ///     The default is <see langword="null" />, which renews every third of <see cref="LeaseDuration" />.
    /// </value>
    public TimeSpan? RenewInterval { get; init; }

    /// <summary>
    ///     Gets the renewal interval the lease loop actually uses.
    /// </summary>
    /// <value>
    ///     <see cref="RenewInterval" /> when set; otherwise every third of <see cref="LeaseDuration" />.
    /// </value>
    public TimeSpan EffectiveRenewInterval => RenewInterval ?? TimeSpan.FromTicks(LeaseDuration.Ticks / 3);

    /// <summary>
    ///     Validates the table names and lease timing values before the lease is used.
    /// </summary>
    /// <exception cref="ArgumentException">
    ///     <see cref="TableName" /> or <see cref="OccurrenceTableName" /> is <see langword="null" />, empty, or whitespace.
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
