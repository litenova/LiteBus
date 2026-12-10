using LiteBus.Projections.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.UnitTests;

/// <summary>
///     Verifies the processed-event marker maps its timestamp with the provider UTC column configuration.
/// </summary>
public sealed class EfCoreProjectionProcessedAtMappingTests
{
    /// <summary>
    ///     Confirms the SQLite mapping converts the processed timestamp to sortable UTC ticks.
    /// </summary>
    [Fact]
    public void AddLiteBusProjectionModel_WhenProviderIsSqlite_ShouldConvertProcessedAtToUtcTicks()
    {
        var modelBuilder = new ModelBuilder();
        modelBuilder.AddLiteBusProjectionModel(provider: EfCoreStorageProvider.Sqlite);

        var property = ProcessedAtProperty(modelBuilder);

        property.GetValueConverter().Should().NotBeNull();
    }

    /// <summary>
    ///     Confirms the MySQL mapping stores the processed timestamp as a microsecond-precision column.
    /// </summary>
    [Fact]
    public void AddLiteBusProjectionModel_WhenProviderIsMySql_ShouldUseDateTime6ForProcessedAt()
    {
        var modelBuilder = new ModelBuilder();
        modelBuilder.AddLiteBusProjectionModel(provider: EfCoreStorageProvider.MySql);

        var property = ProcessedAtProperty(modelBuilder);

        property.GetColumnType().Should().Be("datetime(6)");
    }

    /// <summary>
    ///     Confirms the provider-neutral mapping leaves the processed timestamp without a provider conversion.
    /// </summary>
    [Fact]
    public void AddLiteBusProjectionModel_WhenProviderIsOmitted_ShouldLeaveProcessedAtProviderNeutral()
    {
        var modelBuilder = new ModelBuilder();
        modelBuilder.AddLiteBusProjectionModel();

        var property = ProcessedAtProperty(modelBuilder);

        property.GetValueConverter().Should().BeNull();
        property.GetColumnType().Should().BeNull();
    }

    private static Microsoft.EntityFrameworkCore.Metadata.IMutableProperty ProcessedAtProperty(ModelBuilder modelBuilder)
    {
        return modelBuilder.Model.FindEntityType(typeof(ProjectionProcessedEventEntity))!
            .FindProperty(nameof(ProjectionProcessedEventEntity.ProcessedAt))!;
    }
}
