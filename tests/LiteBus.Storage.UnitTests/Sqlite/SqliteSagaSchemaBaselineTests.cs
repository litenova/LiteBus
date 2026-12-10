using LiteBus.Saga.Storage.Sqlite;

namespace LiteBus.Storage.UnitTests.Sqlite;

/// <summary>
///     Verifies the current SQLite saga schema catalog.
/// </summary>
public sealed class SqliteSagaSchemaBaselineTests
{
    /// <summary>
    ///     Verifies the SQLite saga schema publishes version 2 and its three version 2 files.
    /// </summary>
    [Fact]
    public void SqliteSagaSchema_ShouldPublishCurrentVersionFiles()
    {
        SqliteSagaSchema.CurrentSchemaVersion.Should().Be(2);
        SqliteSagaSchema.SqlFiles.Select(file => file.RelativePath).Should().Equal(
            SqliteSagaSchemaSqlPaths.V2Create,
            SqliteSagaSchemaSqlPaths.V2EnsureIndexes,
            SqliteSagaSchemaSqlPaths.V2Upgrade);
    }
}
