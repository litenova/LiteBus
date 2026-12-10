using System;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LiteBus.Saga.Storage.EntityFrameworkCore;

/// <summary>
///     Fluent API helpers for mapping <see cref="SagaStateEntity" /> across EF Core providers.
/// </summary>
public static class SagaEntityFrameworkCoreModelExtensions
{
    /// <summary>
    ///     Applies portable saga table mapping, composite primary key, concurrency token, and indexes to the model builder.
    /// </summary>
    /// <param name="modelBuilder">The model builder used by the application <see cref="DbContext" />.</param>
    /// <param name="options">Optional store options controlling schema and table names.</param>
    /// <param name="provider">
    ///     An optional storage provider used to apply provider-specific payload column types and SQLite UTC tick
    ///     conversions. When omitted, the mapping remains provider-neutral across SQLite, PostgreSQL, SQL Server, and
    ///     InMemory.
    /// </param>
    /// <returns>The same <paramref name="modelBuilder" /> for chaining.</returns>
    public static ModelBuilder AddLiteBusSagaModel(
        this ModelBuilder modelBuilder,
        EntityFrameworkCoreSagaStoreOptions? options = null,
        EfCoreStorageProvider? provider = null)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        options ??= new EntityFrameworkCoreSagaStoreOptions();
        ConfigureSagaStateEntity(modelBuilder.Entity<SagaStateEntity>(), options, provider);
        return modelBuilder;
    }

    /// <summary>
    ///     Configures one <see cref="SagaStateEntity" /> type for durable saga persistence.
    /// </summary>
    /// <param name="entity">The entity type builder.</param>
    /// <param name="options">Store options controlling schema and table names.</param>
    /// <param name="provider">An optional storage provider.</param>
    internal static void ConfigureSagaStateEntity(
        EntityTypeBuilder<SagaStateEntity> entity,
        EntityFrameworkCoreSagaStoreOptions options,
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

        entity.HasKey(state => new { state.CorrelationId, state.SagaType, state.TenantId });

        entity.Property(state => state.CorrelationId)
            .HasColumnName("correlation_id")
            .IsRequired();

        entity.Property(state => state.SagaType)
            .HasColumnName("saga_type")
            .IsRequired();

        entity.Property(state => state.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        if (provider == EfCoreStorageProvider.SqlServer)
        {
            entity.Property(state => state.CorrelationId).HasMaxLength(192);
            entity.Property(state => state.SagaType).HasMaxLength(192);
            entity.Property(state => state.TenantId).HasMaxLength(64);
        }

        entity.Property(state => state.StateJson)
            .HasColumnName("state_json")
            .ConfigureJsonPayloadColumn<SagaStateEntity>(provider)
            .IsRequired();

        entity.Property(state => state.OptimisticLockVersion)
            .HasColumnName("optimistic_lock_version")
            .IsConcurrencyToken();

        entity.Property(state => state.Status)
            .HasColumnName("status")
            .IsRequired();

        entity.Property(state => state.StatusReason)
            .HasColumnName("status_reason");

        entity.HasIndex(state => new { state.SagaType, state.Status });

        entity.Property(state => state.LastAppliedMessageId)
            .HasColumnName("last_applied_message_id");

        entity.Property(state => state.CreatedAt)
            .HasColumnName("created_at")
            .ConfigureUtcTimestampColumn(provider);

        entity.Property(state => state.UpdatedAt)
            .HasColumnName("updated_at")
            .ConfigureUtcTimestampColumn(provider);
    }
}
