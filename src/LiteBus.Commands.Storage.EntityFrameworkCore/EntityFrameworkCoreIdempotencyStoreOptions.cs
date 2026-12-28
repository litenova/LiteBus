using System;
using LiteBus.Storage.EntityFrameworkCore;

namespace LiteBus.Commands.Storage.EntityFrameworkCore;

/// <summary>
///     Configures the Entity Framework Core command idempotency store.
/// </summary>
public sealed class EntityFrameworkCoreIdempotencyStoreOptions
{
    /// <summary>
    ///     Database schema name that contains the idempotency records table.
    /// </summary>
    /// <value>
    ///     When <see langword="null" /> or whitespace, no explicit schema is configured in the model so each provider
    ///     uses its default schema.
    /// </value>
    public string? SchemaName { get; set; }

    /// <summary>
    ///     Table name that stores command idempotency records.
    /// </summary>
    /// <value>
    ///     Default is <c>litebus_idempotency_keys</c>. Must be non-blank.
    /// </value>
    public string TableName { get; set; } = "litebus_idempotency_keys";

    /// <summary>
    ///     Duration an unsettled claim blocks its key before another caller may take it over.
    /// </summary>
    /// <value>
    ///     Default is five minutes. Must be positive.
    /// </value>
    public TimeSpan ClaimTimeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    ///     Optional storage provider override that replaces provider detection from the <c>DbContext</c>.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default, which detects the provider from the <c>DbContext</c>.
    /// </value>
    public EfCoreStorageProvider? Provider { get; set; }

    /// <summary>
    ///     Checks the configured values before the store is used.
    /// </summary>
    /// <exception cref="ArgumentException"><see cref="TableName" /> is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="ClaimTimeout" /> is zero or negative.</exception>
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(TableName);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ClaimTimeout, TimeSpan.Zero);
    }
}
