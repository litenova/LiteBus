using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using LiteBus.Outbox.Storage.EntityFrameworkCore;

namespace LiteBus.Storage.UnitTests.EntityFrameworkCore.Outbox;

/// <summary>
///     Unit tests for outbox Entity Framework Core model configuration.
/// </summary>
public sealed class OutboxEntityFrameworkCoreModelTests
{
    [Fact]
    public void GetModelBuilderConfiguration_ShouldMapVersion1Columns()
    {
        var modelBuilder = new ModelBuilder();
        modelBuilder.GetModelBuilderConfiguration();

        var entity = modelBuilder.Model.FindEntityType(typeof(OutboxMessageEntity));
        entity.Should().NotBeNull();

        string[] expectedColumns =
        [
            "message_id",
            "contract_name",
            "contract_version",
            "payload",
            "topic",
            "handler",
            "created_at",
            "visible_after",
            "status",
            "attempt_count",
            "lease_owner",
            "lease_generation",
            "lease_expires_at",
            "last_error",
            "correlation_id",
            "causation_id",
            "tenant_id",
            "idempotency_key",
            "trace_context",
            "published_at",
            "last_attempted_at",
            "first_failed_at",
            "dead_lettered_at",
            "last_lease_owner",
            "error_type"
        ];

        var mappedColumns = entity.GetProperties().Select(property => property.GetColumnName());
        mappedColumns.Should().BeEquivalentTo(expectedColumns);
    }

    [Fact]
    public void GetModelBuilderConfiguration_ShouldMapEntityColumns()
    {
        var options = new EntityFrameworkCoreOutboxStoreOptions
        {
            SchemaName = "app",
            TableName = "outbox"
        };

        var modelBuilder = new ModelBuilder();
        modelBuilder.GetModelBuilderConfiguration(options);
        var entity = modelBuilder.Model.FindEntityType(typeof(OutboxMessageEntity));

        entity.Should().NotBeNull();
        entity.GetTableName().Should().Be("outbox");
        entity.GetSchema().Should().Be("app");

        var hasTenantScopedIdempotencyIndex = entity.GetIndexes().Any(index =>
            index.Properties.Select(property => property.Name).SequenceEqual(
                [nameof(OutboxMessageEntity.TenantId), nameof(OutboxMessageEntity.IdempotencyKey)]) &&
            index.IsUnique &&
            index.GetFilter() == "idempotency_key IS NOT NULL");

        hasTenantScopedIdempotencyIndex.Should().BeTrue();
    }

    [Fact]
    public void GetModelBuilderConfiguration_ShouldMapTraceContextAsJsonbWhenProviderSpecified()
    {
        var modelBuilder = new ModelBuilder();
        modelBuilder.GetModelBuilderConfiguration(provider: EfCoreStorageProvider.PostgreSql);

        var entity = modelBuilder.Model.FindEntityType(typeof(OutboxMessageEntity));
        var traceContext = entity!.FindProperty(nameof(OutboxMessageEntity.TraceContext));

        traceContext.Should().NotBeNull();
        traceContext.GetColumnName().Should().Be("trace_context");
        traceContext.GetColumnType().Should().Be("jsonb");
        traceContext.IsNullable.Should().BeTrue();
    }

    [Fact]
    public void GetModelBuilderConfiguration_ShouldMapTimestampsToMicrosecondDatetimeOnMySql()
    {
        var modelBuilder = new ModelBuilder();
        modelBuilder.GetModelBuilderConfiguration(provider: EfCoreStorageProvider.MySql);

        var entity = modelBuilder.Model.FindEntityType(typeof(OutboxMessageEntity));
        var timestamps = entity!.GetProperties()
            .Where(property => property.ClrType == typeof(DateTimeOffset) || property.ClrType == typeof(DateTimeOffset?))
            .ToList();

        timestamps.Should().HaveCount(7);
        timestamps.Should().AllSatisfy(property => property.GetColumnType().Should().Be("datetime(6)"));
    }

    [Fact]
    public void GetModelBuilderConfiguration_ShouldMarkLeaseGenerationAsConcurrencyToken()
    {
        var modelBuilder = new ModelBuilder();
        modelBuilder.GetModelBuilderConfiguration();

        var entity = modelBuilder.Model.FindEntityType(typeof(OutboxMessageEntity));
        var leaseGeneration = entity!.FindProperty(nameof(OutboxMessageEntity.LeaseGeneration));

        leaseGeneration.Should().NotBeNull();
        leaseGeneration.IsConcurrencyToken.Should().BeTrue();
    }

    [Fact]
    public void GetModelBuilderConfiguration_ShouldBoundTenantAndIdempotencyColumnsOnSqlServer()
    {
        var modelBuilder = new ModelBuilder();
        modelBuilder.GetModelBuilderConfiguration(provider: EfCoreStorageProvider.SqlServer);

        var entity = modelBuilder.Model.FindEntityType(typeof(OutboxMessageEntity));
        entity.Should().NotBeNull();

        var tenantId = entity!.FindProperty(nameof(OutboxMessageEntity.TenantId));
        var idempotencyKey = entity.FindProperty(nameof(OutboxMessageEntity.IdempotencyKey));

        tenantId.Should().NotBeNull();
        idempotencyKey.Should().NotBeNull();
        tenantId!.GetMaxLength().Should().Be(256);
        idempotencyKey!.GetMaxLength().Should().Be(450);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(EfCoreStorageProvider.PostgreSql)]
    [InlineData(EfCoreStorageProvider.Sqlite)]
    [InlineData(EfCoreStorageProvider.MySql)]
    public void GetModelBuilderConfiguration_ShouldLeaveTenantAndIdempotencyColumnsUnboundedOutsideSqlServer(
        EfCoreStorageProvider? provider)
    {
        var modelBuilder = new ModelBuilder();
        modelBuilder.GetModelBuilderConfiguration(provider: provider);

        var entity = modelBuilder.Model.FindEntityType(typeof(OutboxMessageEntity));
        entity.Should().NotBeNull();

        entity!.FindProperty(nameof(OutboxMessageEntity.TenantId))!.GetMaxLength().Should().BeNull();
        entity.FindProperty(nameof(OutboxMessageEntity.IdempotencyKey))!.GetMaxLength().Should().BeNull();
    }
}
