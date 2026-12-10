using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Storage.PostgreSql;
using LiteBus.Storage.Testing;
using LiteBus.Testing;

namespace LiteBus.Storage.IntegrationTests.PostgreSql;

/// <summary>
///     Runs the shared saga store contracts against the PostgreSQL saga store.
/// </summary>
public sealed class PostgreSqlSagaStoreContractTests : SagaStoreContractTests, IClassFixture<PostgreSqlFixture>
{
    /// <summary>
    ///     The shared PostgreSQL fixture that owns the test database.
    /// </summary>
    private readonly PostgreSqlFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PostgreSqlSagaStoreContractTests" /> class.
    /// </summary>
    /// <param name="fixture">The shared PostgreSQL fixture.</param>
    public PostgreSqlSagaStoreContractTests(PostgreSqlFixture fixture)
    {
        _fixture = fixture;
        Skip.IfNot(_fixture.IsAvailable, PostgreSqlFixture.DockerRequiredMessage);
    }

    /// <summary>
    ///     Creates a saga store isolated for one test case.
    /// </summary>
    /// <returns>The store under test, starting empty.</returns>
    protected override ISagaStore CreateStore()
    {
        var options = new PostgreSqlSagaStoreOptions
        {
            SchemaName = PostgreSqlTestInfrastructure.TestSchemaName,
            TableName = $"saga_{Guid.NewGuid():N}"
        };

        PostgreSqlSagaSchema.EnsureAsync(_fixture.DataSource, options).GetAwaiter().GetResult();

        return new PostgreSqlSagaStore(
            _fixture.DataSource,
            new SystemTextJsonMessageSerializer(),
            options);
    }
}
