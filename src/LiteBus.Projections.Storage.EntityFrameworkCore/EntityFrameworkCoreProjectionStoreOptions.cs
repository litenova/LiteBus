using System;
using LiteBus.Storage.EntityFrameworkCore;

namespace LiteBus.Projections.Storage.EntityFrameworkCore;

/// <summary>
///     Configures the Entity Framework Core projection processed-event store.
/// </summary>
public sealed class EntityFrameworkCoreProjectionStoreOptions
{
    /// <summary>
    ///     Optional database schema name for the processed-events table.
    /// </summary>
    /// <value>
    ///     Default is <see langword="null" />. When <see langword="null" /> or whitespace, no explicit schema is
    ///     configured in the model, so each provider uses its default schema.
    /// </value>
    public string? SchemaName { get; set; }

    /// <summary>
    ///     Table name that stores durable projection processed-event rows.
    /// </summary>
    /// <value>
    ///     Default is <c>litebus_projection_processed_events</c>. Blank values are rejected by <see cref="Validate" />.
    /// </value>
    public string TableName { get; set; } = "litebus_projection_processed_events";

    /// <summary>
    ///     Optional storage provider override.
    /// </summary>
    /// <value><see langword="null" /> by default. When set, the runner resolves this provider for the context.</value>
    public EfCoreStorageProvider? Provider { get; set; }

    /// <summary>
    ///     Composite-key accessors used to decompose read-model keys into primary-key components.
    /// </summary>
    /// <value>The registry holding one accessor per key type that cannot be matched by member name.</value>
    public ProjectionKeyAccessorRegistry KeyAccessors { get; } = new();

    /// <summary>
    ///     Throws when <see cref="TableName" /> is blank.
    /// </summary>
    /// <exception cref="ArgumentException"><see cref="TableName" /> is blank.</exception>
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(TableName);
    }
}
