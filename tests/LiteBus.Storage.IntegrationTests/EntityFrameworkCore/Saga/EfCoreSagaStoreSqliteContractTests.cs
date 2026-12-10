using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Storage.EntityFrameworkCore;
using LiteBus.Storage.Testing;

namespace LiteBus.Storage.IntegrationTests.EntityFrameworkCore.Saga;

/// <summary>
///     Runs the shared saga store contracts against the Entity Framework Core adapter with file-backed SQLite WAL.
/// </summary>
public sealed class EfCoreSagaStoreSqliteContractTests : SagaStoreContractTests, IClassFixture<SagaSqliteWalFixture>
{
    /// <summary>
    ///     The fixture that owns the isolated database file.
    /// </summary>
    private readonly SagaSqliteWalFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreSagaStoreSqliteContractTests" /> class.
    /// </summary>
    /// <param name="fixture">The SQLite fixture.</param>
    public EfCoreSagaStoreSqliteContractTests(SagaSqliteWalFixture fixture)
    {
        _fixture = fixture;
    }

    /// <inheritdoc />
    protected override ISagaStore CreateStore()
    {
        _fixture.ResetAsync().GetAwaiter().GetResult();
        var options = SagaSqliteWalFixture.StoreOptions();

        return new EfCoreSagaStore<IntegrationSagaDbContext>(
            token => Task.FromResult(_fixture.CreateContext()),
            new SystemTextJsonMessageSerializer(),
            options);
    }
}
