using System;
using LiteBus.Storage.EntityFrameworkCore;

namespace LiteBus.Saga.Storage.EntityFrameworkCore;

/// <summary>
///     Configures the Entity Framework Core durable saga state store.
/// </summary>
public sealed class EntityFrameworkCoreSagaStoreOptions
{
    /// <summary>
    ///     Gets or sets the optional database schema name containing the saga states table.
    /// </summary>
    /// <value>
    ///     When <see langword="null" /> or whitespace, no explicit schema is configured in the model so each provider
    ///     uses its default schema.
    /// </value>
    public string? SchemaName { get; set; }

    /// <summary>
    ///     Gets or sets the table name that stores durable saga state rows.
    /// </summary>
    public string TableName { get; set; } = "litebus_saga_states";

    /// <summary>
    ///     Gets or sets an optional storage provider override.
    /// </summary>
    public EfCoreStorageProvider? Provider { get; set; }

    /// <summary>
    ///     Validates the configured options before use.
    /// </summary>
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(TableName);
    }
}
