using System;
using LiteBus.Storage.EntityFrameworkCore;

namespace LiteBus.Saga.Storage.EntityFrameworkCore;

/// <summary>
///     Configures the Entity Framework Core durable saga state store.
/// </summary>
public sealed class EntityFrameworkCoreSagaStoreOptions
{
    /// <summary>
    ///     Optional database schema name containing the saga states table.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default. When <see langword="null" /> or whitespace, the model configures no
    ///     schema so each provider uses its default schema.
    /// </value>
    public string? SchemaName { get; set; }

    /// <summary>
    ///     Table name that stores durable saga state rows.
    /// </summary>
    /// <value>
    ///     Default is <c>litebus_saga_states</c>. Blank values are rejected by <c>Validate</c>.
    /// </value>
    public string TableName { get; set; } = "litebus_saga_states";

    /// <summary>
    ///     Optional storage provider override.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default; the store resolves the provider from the database context.
    /// </value>
    public EfCoreStorageProvider? Provider { get; set; }

    /// <summary>
    ///     Validates the configured options before use.
    /// </summary>
    /// <exception cref="ArgumentException"><see cref="TableName" /> is blank.</exception>
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(TableName);
    }
}
