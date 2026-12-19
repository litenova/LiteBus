using System;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LiteBus.Outbox.Storage.EntityFrameworkCore;

/// <summary>
///     Fluent API helpers for mapping <see cref="OutboxMessageEntity" /> in application migrations.
/// </summary>
public static class OutboxEntityFrameworkCoreModelExtensions
{
    /// <summary>
    ///     Applies outbox table mapping, indexes, and column constraints to the model builder.
    /// </summary>
    /// <param name="modelBuilder">The model builder used by the application <see cref="DbContext" />.</param>
    /// <param name="options">Optional store options that control schema and table names.</param>
    /// <param name="provider">
    ///     An optional storage provider used to apply store-specific JSON column types, timestamp mappings, and
    ///     SQL Server index key length limits. When omitted, payload and trace columns remain provider-neutral
    ///     strings and applications should set column types and lengths explicitly if needed.
    /// </param>
    /// <returns>The same <paramref name="modelBuilder" /> for chaining.</returns>
    public static ModelBuilder GetModelBuilderConfiguration(
        this ModelBuilder modelBuilder,
        EntityFrameworkCoreOutboxStoreOptions? options = null,
        EfCoreStorageProvider? provider = null)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        options ??= new EntityFrameworkCoreOutboxStoreOptions();
        ConfigureOutboxMessageEntity(modelBuilder.Entity<OutboxMessageEntity>(), options, provider);
        return modelBuilder;
    }

    /// <summary>
    ///     Configures one <see cref="OutboxMessageEntity" /> type for outbox persistence.
    /// </summary>
    /// <param name="entity">The entity type builder.</param>
    /// <param name="options">Store options that control schema and table names.</param>
    /// <param name="provider">
    ///     An optional storage provider used to apply store-specific JSON column types, timestamp mappings, and
    ///     SQL Server index key length limits.
    /// </param>
    internal static void ConfigureOutboxMessageEntity(
        EntityTypeBuilder<OutboxMessageEntity> entity,
        EntityFrameworkCoreOutboxStoreOptions options,
        EfCoreStorageProvider? provider = null)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(options);

        if (provider is EfCoreStorageProvider.MySql or EfCoreStorageProvider.Sqlite)
        {
            entity.ToTable(options.TableName);
        }
        else
        {
            entity.ToTable(options.TableName, options.SchemaName);
        }
        entity.HasKey(message => message.Id);

        entity.Property(message => message.Id)
            .HasColumnName("message_id")
            .ValueGeneratedNever();

        entity.Property(message => message.ContractName)
            .HasColumnName("contract_name")
            .IsRequired();

        entity.Property(message => message.ContractVersion)
            .HasColumnName("contract_version");

        entity.Property(message => message.Payload)
            .HasColumnName("payload")
            .ConfigureJsonPayloadColumn<OutboxMessageEntity>(provider)
            .IsRequired();

        entity.Property(message => message.Topic)
            .HasColumnName("topic");

        entity.Property(message => message.Handler)
            .HasColumnName("handler");

        entity.Property(message => message.CreatedAt)
            .HasColumnName("created_at")
            .ConfigureUtcTimestampColumn(provider);

        entity.Property(message => message.VisibleAfter)
            .HasColumnName("visible_after")
            .ConfigureUtcTimestampColumn(provider);

        entity.Property(message => message.Status)
            .HasColumnName("status")
            .HasConversion<int>();

        entity.Property(message => message.AttemptCount)
            .HasColumnName("attempt_count");

        entity.Property(message => message.LeaseOwner)
            .HasColumnName("lease_owner");

        entity.Property(message => message.LeaseGeneration)
            .HasColumnName("lease_generation")
            .IsConcurrencyToken();

        entity.Property(message => message.LeaseExpiresAt)
            .HasColumnName("lease_expires_at")
            .ConfigureUtcTimestampColumn(provider);

        entity.Property(message => message.LastError)
            .HasColumnName("last_error");

        entity.Property(message => message.CorrelationId)
            .HasColumnName("correlation_id");

        entity.Property(message => message.CausationId)
            .HasColumnName("causation_id");

        entity.Property(message => message.TenantId)
            .HasColumnName("tenant_id");

        entity.Property(message => message.IdempotencyKey)
            .HasColumnName("idempotency_key");

        if (provider == EfCoreStorageProvider.SqlServer)
        {
            entity.Property(message => message.TenantId).HasMaxLength(256);
            entity.Property(message => message.IdempotencyKey).HasMaxLength(450);
        }

        entity.HasIndex(message => new { message.TenantId, message.IdempotencyKey })
            .IsUnique()
            .HasFilter("idempotency_key IS NOT NULL");

        entity.Property(message => message.TraceContext)
            .HasColumnName("trace_context")
            .ConfigureJsonTraceContextColumn<OutboxMessageEntity>(provider);

        entity.Property(message => message.PublishedAt)
            .HasColumnName("published_at")
            .ConfigureUtcTimestampColumn(provider);

        entity.Property(message => message.LastAttemptedAt)
            .HasColumnName("last_attempted_at")
            .ConfigureUtcTimestampColumn(provider);

        entity.Property(message => message.FirstFailedAt)
            .HasColumnName("first_failed_at")
            .ConfigureUtcTimestampColumn(provider);

        entity.Property(message => message.DeadLetteredAt)
            .HasColumnName("dead_lettered_at")
            .ConfigureUtcTimestampColumn(provider);

        entity.Property(message => message.LastLeaseOwner)
            .HasColumnName("last_lease_owner");

        entity.Property(message => message.ErrorType)
            .HasColumnName("error_type");

        entity.HasIndex(message => new { message.Status, message.VisibleAfter, message.LeaseExpiresAt, message.CreatedAt });

        entity.HasIndex(message => message.CreatedAt)
            .HasDatabaseName("IX_LiteBus_Outbox_CreatedAt");

        entity.HasIndex(message => message.Topic)
            .HasFilter("topic IS NOT NULL");
    }
}
