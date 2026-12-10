using System;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LiteBus.Projections.Storage.EntityFrameworkCore;

/// <summary>
///     Fluent API helpers for mapping <see cref="ProjectionProcessedEventEntity" /> across EF Core providers.
/// </summary>
public static class ProjectionEntityFrameworkCoreModelExtensions
{
    /// <summary>
    ///     Applies portable projection marker table mapping and the composite primary key to the model builder.
    /// </summary>
    /// <param name="modelBuilder">The model builder used by the application <see cref="DbContext" />.</param>
    /// <param name="options">Optional store options controlling schema and table names.</param>
    /// <param name="provider">
    ///     An optional storage provider used to apply SQLite and MySQL table naming and SQL Server key length
    ///     limits. When omitted, the mapping remains provider-neutral across SQLite, PostgreSQL, SQL Server, and
    ///     InMemory.
    /// </param>
    /// <returns>The same <paramref name="modelBuilder" /> for chaining.</returns>
    public static ModelBuilder AddLiteBusProjectionModel(
        this ModelBuilder modelBuilder,
        EntityFrameworkCoreProjectionStoreOptions? options = null,
        EfCoreStorageProvider? provider = null)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        options ??= new EntityFrameworkCoreProjectionStoreOptions();
        ConfigureProcessedEventEntity(modelBuilder.Entity<ProjectionProcessedEventEntity>(), options, provider);
        return modelBuilder;
    }

    /// <summary>
    ///     Configures one <see cref="ProjectionProcessedEventEntity" /> type for projection deduplication markers.
    /// </summary>
    /// <param name="entity">The entity type builder.</param>
    /// <param name="options">Store options controlling schema and table names.</param>
    /// <param name="provider">An optional storage provider.</param>
    internal static void ConfigureProcessedEventEntity(
        EntityTypeBuilder<ProjectionProcessedEventEntity> entity,
        EntityFrameworkCoreProjectionStoreOptions options,
        EfCoreStorageProvider? provider = null)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(options);

        if (provider is EfCoreStorageProvider.MySql or EfCoreStorageProvider.Sqlite ||
            string.IsNullOrWhiteSpace(options.SchemaName))
        {
            entity.ToTable(options.TableName);
        }
        else
        {
            entity.ToTable(options.TableName, options.SchemaName);
        }

        entity.HasKey(marker => new { marker.EventId, marker.ProjectionName });

        entity.Property(marker => marker.EventId)
            .HasColumnName("event_id")
            .IsRequired();

        entity.Property(marker => marker.ProjectionName)
            .HasColumnName("projection_name")
            .IsRequired();

        if (provider == EfCoreStorageProvider.SqlServer)
        {
            entity.Property(marker => marker.EventId).HasMaxLength(192);
            entity.Property(marker => marker.ProjectionName).HasMaxLength(192);
        }

        entity.Property(marker => marker.ProcessedAt)
            .HasColumnName("processed_at")
            .ConfigureUtcTimestampColumn(provider);
    }
}
