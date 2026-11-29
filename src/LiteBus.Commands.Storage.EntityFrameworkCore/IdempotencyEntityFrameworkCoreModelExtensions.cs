using System;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LiteBus.Commands.Storage.EntityFrameworkCore;

/// <summary>
///     Fluent API helpers for mapping <see cref="IdempotencyRecordEntity" /> across EF Core providers.
/// </summary>
public static class IdempotencyEntityFrameworkCoreModelExtensions
{
    /// <summary>
    ///     Applies portable idempotency table mapping, keys, and indexes to the model builder.
    /// </summary>
    /// <param name="modelBuilder">The model builder used by the application <see cref="DbContext" />.</param>
    /// <param name="options">Optional store options that control schema and table names.</param>
    /// <param name="provider">
    ///     An optional storage provider used to apply provider-specific column types and SQLite UTC tick conversions.
    ///     When omitted, the mapping remains provider-neutral across SQLite, PostgreSQL, SQL Server, and InMemory.
    /// </param>
    /// <returns>The same <paramref name="modelBuilder" /> for chaining.</returns>
    public static ModelBuilder AddLiteBusIdempotencyModel(
        this ModelBuilder modelBuilder,
        EntityFrameworkCoreIdempotencyStoreOptions? options = null,
        EfCoreStorageProvider? provider = null)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        options ??= new EntityFrameworkCoreIdempotencyStoreOptions();
        ConfigureIdempotencyRecordEntity(modelBuilder.Entity<IdempotencyRecordEntity>(), options, provider);
        return modelBuilder;
    }

    /// <summary>
    ///     Configures one <see cref="IdempotencyRecordEntity" /> type for idempotency persistence.
    /// </summary>
    /// <param name="entity">The entity type builder.</param>
    /// <param name="options">Store options that control schema and table names.</param>
    /// <param name="provider">An optional storage provider.</param>
    internal static void ConfigureIdempotencyRecordEntity(
        EntityTypeBuilder<IdempotencyRecordEntity> entity,
        EntityFrameworkCoreIdempotencyStoreOptions options,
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

        entity.HasKey(record => record.IdempotencyKey);

        entity.Property(record => record.IdempotencyKey)
            .HasColumnName("idempotency_key")
            .HasMaxLength(450)
            .ValueGeneratedNever()
            .IsRequired();

        var payloadProperty = entity.Property(record => record.Payload)
            .HasColumnName("payload");

        if (provider is not null)
        {
            payloadProperty.HasColumnType(EfCoreRelationalModelColumnTypes.GetPayloadColumnType(provider.Value));
        }

        entity.Property(record => record.Fingerprint)
            .HasColumnName("fingerprint")
            .HasMaxLength(256);

        entity.Property(record => record.IsCompleted)
            .HasColumnName("is_completed");

        entity.Property(record => record.ClaimedAt)
            .HasColumnName("claimed_at")
            .ConfigureUtcTimestampColumn(provider);

        entity.Property(record => record.CompletedAt)
            .HasColumnName("completed_at")
            .ConfigureUtcTimestampColumn(provider);

        entity.Property(record => record.ClaimToken)
            .HasColumnName("claim_token")
            .HasMaxLength(128);

        entity.HasIndex(record => record.CompletedAt);
    }
}
