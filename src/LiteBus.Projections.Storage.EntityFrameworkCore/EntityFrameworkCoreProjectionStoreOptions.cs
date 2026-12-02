using System;
using LiteBus.Storage.EntityFrameworkCore;

namespace LiteBus.Projections.Storage.EntityFrameworkCore;

/// <summary>
///     Configures the Entity Framework Core projection processed-event store.
/// </summary>
public sealed class EntityFrameworkCoreProjectionStoreOptions
{
    /// <summary>
    ///     Gets or sets the optional database schema name containing the processed events table.
    /// </summary>
    /// <value>
    ///     When <see langword="null" /> or whitespace, no explicit schema is configured in the model so each provider
    ///     uses its default schema.
    /// </value>
    public string? SchemaName { get; set; }

    /// <summary>
    ///     Gets or sets the table name that stores durable projection processed-event rows.
    /// </summary>
    public string TableName { get; set; } = "litebus_projection_processed_events";

    /// <summary>
    ///     Gets or sets an optional storage provider override.
    /// </summary>
    public EfCoreStorageProvider? Provider { get; set; }

    /// <summary>
    ///     Gets the composite-key accessors used to decompose read-model keys into primary-key components.
    /// </summary>
    /// <value>The registry holding one accessor per key type that cannot be matched by member name.</value>
    public ProjectionKeyAccessorRegistry KeyAccessors { get; } = new();

    /// <summary>
    ///     Validates the configured options before use.
    /// </summary>
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(TableName);
    }
}
