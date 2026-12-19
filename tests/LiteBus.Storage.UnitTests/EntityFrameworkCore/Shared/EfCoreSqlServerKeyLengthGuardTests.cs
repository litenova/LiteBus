using LiteBus.Auditing.Storage.EntityFrameworkCore;
using LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;
using LiteBus.Commands.Storage.EntityFrameworkCore;
using LiteBus.Inbox.Storage.EntityFrameworkCore;
using LiteBus.Outbox.Storage.EntityFrameworkCore;
using LiteBus.Projections.Storage.EntityFrameworkCore;
using LiteBus.Saga.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace LiteBus.Storage.UnitTests.EntityFrameworkCore.Shared;

/// <summary>
///     Verifies every Entity Framework Core storage model stays within SQL Server primary-key and nonclustered index key
///     byte limits.
/// </summary>
public sealed class EfCoreSqlServerKeyLengthGuardTests
{
    private const int SqlServerClusteredKeyMaxBytes = 900;
    private const int SqlServerNonclusteredKeyMaxBytes = 1700;
    private const int SqlServerDefaultIndexedNvarcharLength = 450;

    [Fact]
    public void AllEfCoreStorageModels_WhenConfiguredForSqlServer_ShouldStayWithinKeyLengthLimits()
    {
        var modelBuilder = new ModelBuilder();

        modelBuilder.GetModelBuilderConfiguration(new EntityFrameworkCoreOutboxStoreOptions(), EfCoreStorageProvider.SqlServer);
        modelBuilder.GetModelBuilderConfiguration(new EntityFrameworkCoreInboxStoreOptions(), EfCoreStorageProvider.SqlServer);
        modelBuilder.AddLiteBusSagaModel(new EntityFrameworkCoreSagaStoreOptions(), EfCoreStorageProvider.SqlServer);
        modelBuilder.AddLiteBusProjectionModel(new EntityFrameworkCoreProjectionStoreOptions(), EfCoreStorageProvider.SqlServer);
        modelBuilder.GetModelBuilderConfiguration(new EntityFrameworkCoreAuditStoreOptions(), EfCoreStorageProvider.SqlServer);
        modelBuilder.AddLiteBusRecurringModel(new EntityFrameworkCoreRecurringLeaseOptions(), EfCoreStorageProvider.SqlServer);
        modelBuilder.AddLiteBusIdempotencyModel(new EntityFrameworkCoreIdempotencyStoreOptions(), EfCoreStorageProvider.SqlServer);

        var entityTypes = modelBuilder.Model.GetEntityTypes().ToList();
        entityTypes.Should().HaveCount(10);

        foreach (var entityType in entityTypes)
        {
            var primaryKey = entityType.FindPrimaryKey();
            primaryKey.Should().NotBeNull($"entity '{entityType.Name}' must define a primary key");

            var pkBytes = ComputeSqlServerKeyBytes(primaryKey!.Properties);
            pkBytes.Should().BeLessThanOrEqualTo(
                SqlServerClusteredKeyMaxBytes,
                $"primary key on '{entityType.ClrType.Name}' ({FormatColumns(primaryKey.Properties)}) exceeds SQL Server's 900-byte clustered key limit");

            foreach (var index in entityType.GetIndexes())
            {
                var indexBytes = ComputeSqlServerKeyBytes(index.Properties);
                indexBytes.Should().BeLessThanOrEqualTo(
                    SqlServerNonclusteredKeyMaxBytes,
                    $"index on '{entityType.ClrType.Name}' ({FormatColumns(index.Properties)}) exceeds SQL Server's 1,700-byte nonclustered key limit");
            }
        }
    }

    private static int ComputeSqlServerKeyBytes(IEnumerable<IMutablePropertyBase> properties)
    {
        var total = 0;

        foreach (var propertyBase in properties)
        {
            if (propertyBase is not IMutableProperty property)
            {
                throw new InvalidOperationException($"Unexpected non-scalar key property '{propertyBase.Name}'.");
            }
            var clrType = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;

            if (clrType == typeof(string))
            {
                var maxLength = property.GetMaxLength() ?? SqlServerDefaultIndexedNvarcharLength;
                total += maxLength * 2;
            }
            else if (clrType == typeof(Guid))
            {
                total += 16;
            }
            else if (clrType == typeof(DateTimeOffset))
            {
                total += 10;
            }
            else if (clrType == typeof(DateTime) || clrType == typeof(long) || clrType == typeof(ulong))
            {
                total += 8;
            }
            else if (clrType == typeof(int) || clrType == typeof(uint) || clrType.IsEnum)
            {
                total += 4;
            }
            else if (clrType == typeof(short) || clrType == typeof(ushort))
            {
                total += 2;
            }
            else if (clrType == typeof(bool) || clrType == typeof(byte))
            {
                total += 1;
            }
            else
            {
                throw new InvalidOperationException(
                    $"Unhandled indexed CLR type '{clrType.FullName}' on '{property.DeclaringType.Name}.{property.Name}'.");
            }
        }

        return total;
    }

    private static string FormatColumns(IEnumerable<IMutablePropertyBase> properties)
    {
        return string.Join(
            ", ",
            properties.OfType<IMutableProperty>().Select(static property =>
                $"{property.GetColumnName()}({property.GetMaxLength()?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "default"})"));
    }
}
