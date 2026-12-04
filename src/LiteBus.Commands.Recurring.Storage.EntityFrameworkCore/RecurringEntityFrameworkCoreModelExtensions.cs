using System;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;

/// <summary>
///     Fluent API helpers for mapping recurring lease and occurrence entities across EF Core providers.
/// </summary>
public static class RecurringEntityFrameworkCoreModelExtensions
{
    /// <summary>
    ///     Applies portable recurring lease and occurrence table mappings, keys, and indexes to the model builder.
    /// </summary>
    /// <param name="modelBuilder">The model builder used by the application <see cref="DbContext" />.</param>
    /// <param name="options">Optional lease and occurrence store options controlling schema and table names.</param>
    /// <param name="provider">
    ///     An optional storage provider used to apply SQLite UTC tick conversions and MySQL timestamp precision.
    ///     When omitted, the mapping remains provider-neutral across SQLite, PostgreSQL, SQL Server, and InMemory.
    /// </param>
    /// <returns>The same <paramref name="modelBuilder" /> for chaining.</returns>
    public static ModelBuilder AddLiteBusRecurringModel(
        this ModelBuilder modelBuilder,
        EntityFrameworkCoreRecurringLeaseOptions? options = null,
        EfCoreStorageProvider? provider = null)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        options ??= new EntityFrameworkCoreRecurringLeaseOptions();
        ConfigureRecurringLeaseEntity(modelBuilder.Entity<RecurringLeaseEntity>(), options, provider);
        ConfigureRecurringOccurrenceEntity(modelBuilder.Entity<RecurringOccurrenceEntity>(), options, provider);
        return modelBuilder;
    }

    /// <summary>
    ///     Configures one <see cref="RecurringLeaseEntity" /> type for recurring lease persistence.
    /// </summary>
    /// <param name="entity">The entity type builder.</param>
    /// <param name="options">Store options controlling schema and table names.</param>
    /// <param name="provider">An optional storage provider.</param>
    internal static void ConfigureRecurringLeaseEntity(
        EntityTypeBuilder<RecurringLeaseEntity> entity,
        EntityFrameworkCoreRecurringLeaseOptions options,
        EfCoreStorageProvider? provider = null)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(options);

        ConfigureTable(entity, options.TableName, options.SchemaName, provider);

        entity.HasKey(lease => lease.LeaseName);

        entity.Property(lease => lease.LeaseName)
            .HasColumnName("lease_name")
            .HasMaxLength(450)
            .ValueGeneratedNever()
            .IsRequired();

        entity.Property(lease => lease.Holder)
            .HasColumnName("holder")
            .HasMaxLength(256)
            .IsRequired();

        entity.Property(lease => lease.AcquiredAt)
            .HasColumnName("acquired_at")
            .ConfigureUtcTimestampColumn(provider);

        entity.Property(lease => lease.ExpiresAt)
            .HasColumnName("expires_at")
            .ConfigureUtcTimestampColumn(provider);

        entity.Property(lease => lease.RenewedAt)
            .HasColumnName("renewed_at")
            .ConfigureUtcTimestampColumn(provider);
    }

    /// <summary>
    ///     Configures one <see cref="RecurringOccurrenceEntity" /> type for recurring occurrence persistence.
    /// </summary>
    /// <param name="entity">The entity type builder.</param>
    /// <param name="options">Store options controlling schema and table names.</param>
    /// <param name="provider">An optional storage provider.</param>
    internal static void ConfigureRecurringOccurrenceEntity(
        EntityTypeBuilder<RecurringOccurrenceEntity> entity,
        EntityFrameworkCoreRecurringLeaseOptions options,
        EfCoreStorageProvider? provider = null)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(options);

        ConfigureTable(entity, options.OccurrenceTableName, options.SchemaName, provider);

        entity.HasKey(occurrence => occurrence.OccurrenceKey);

        entity.Property(occurrence => occurrence.OccurrenceKey)
            .HasColumnName("occurrence_key")
            .HasMaxLength(450)
            .ValueGeneratedNever()
            .IsRequired();

        entity.Property(occurrence => occurrence.LoopName)
            .HasColumnName("loop_name")
            .HasMaxLength(450)
            .IsRequired();

        entity.Property(occurrence => occurrence.TenantId)
            .HasColumnName("tenant_id")
            .HasMaxLength(256);

        entity.Property(occurrence => occurrence.ScheduledAt)
            .HasColumnName("scheduled_at")
            .ConfigureUtcTimestampColumn(provider);

        entity.Property(occurrence => occurrence.RecordedAt)
            .HasColumnName("recorded_at")
            .ConfigureUtcTimestampColumn(provider);

        entity.HasIndex(occurrence => new
        {
            occurrence.LoopName,
            occurrence.TenantId,
            occurrence.ScheduledAt,
            occurrence.RecordedAt
        });
    }

    /// <summary>
    ///     Maps an entity to its configured table and optional schema.
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The entity type builder.</param>
    /// <param name="tableName">The table name.</param>
    /// <param name="schemaName">The optional schema name.</param>
    /// <param name="provider">The optional target provider.</param>
    private static void ConfigureTable<TEntity>(
        EntityTypeBuilder<TEntity> entity,
        string tableName,
        string? schemaName,
        EfCoreStorageProvider? provider)
        where TEntity : class
    {
        if (provider is EfCoreStorageProvider.MySql or EfCoreStorageProvider.Sqlite ||
            string.IsNullOrWhiteSpace(schemaName))
        {
            entity.ToTable(tableName);
        }
        else
        {
            entity.ToTable(tableName, schemaName);
        }
    }
}
