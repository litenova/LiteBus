using System;
using LiteBus.Storage.EntityFrameworkCore;

namespace LiteBus.Commands.Storage.EntityFrameworkCore;

/// <summary>
///     Configures the Entity Framework Core command idempotency store.
/// </summary>
public sealed class EntityFrameworkCoreIdempotencyStoreOptions
{
    /// <summary>
    ///     Gets or sets the optional database schema name that contains the idempotency records table.
    /// </summary>
    /// <value>
    ///     When <see langword="null" /> or whitespace, no explicit schema is configured in the model so each provider
    ///     uses its default schema.
    /// </value>
    public string? SchemaName { get; set; }

    /// <summary>
    ///     Gets or sets the table name that stores command idempotency records.
    /// </summary>
    public string TableName { get; set; } = "litebus_idempotency_keys";

    /// <summary>
    ///     Gets or sets how long an unsettled claim blocks its key before a new caller may take it over.
    /// </summary>
    /// <value>
    ///     The claim timeout, defaulting to five minutes. Must be positive.
    /// </value>
    public TimeSpan ClaimTimeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    ///     Gets or sets an optional storage provider override.
    /// </summary>
    public EfCoreStorageProvider? Provider { get; set; }

    /// <summary>
    ///     Validates the configured values before the store is used.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="ClaimTimeout" /> is zero or negative.</exception>
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(TableName);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ClaimTimeout, TimeSpan.Zero);
    }
}
