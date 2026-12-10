using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Storage.Marten;
using LiteBus.Storage.IntegrationTests.PostgreSql;
using LiteBus.Storage.Testing;
using Marten;

namespace LiteBus.Storage.IntegrationTests.Marten;

/// <summary>
///     Runs the shared saga store contracts against the Marten saga store.
/// </summary>
public sealed class MartenSagaStoreContractTests : SagaStoreContractTests, IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    /// <summary>
    ///     The document stores created for contract cases, disposed after each test.
    /// </summary>
    private readonly List<IDocumentStore> _documentStores = [];

    /// <summary>
    ///     The shared PostgreSQL fixture that owns the test database.
    /// </summary>
    private readonly PostgreSqlFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="MartenSagaStoreContractTests" /> class.
    /// </summary>
    /// <param name="fixture">The shared PostgreSQL fixture.</param>
    public MartenSagaStoreContractTests(PostgreSqlFixture fixture)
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
        var documentStore = DocumentStore.For(options =>
        {
            options.Connection(_fixture.ConnectionString);
            options.DatabaseSchemaName = $"marten_saga_{Guid.NewGuid():N}";
        });

        _documentStores.Add(documentStore);

        return new MartenSagaStore(documentStore, new SystemTextJsonMessageSerializer());
    }

    /// <inheritdoc />
    public Task InitializeAsync()
    {
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        foreach (var documentStore in _documentStores)
        {
            await documentStore.DisposeAsync().ConfigureAwait(false);
        }

        _documentStores.Clear();
    }
}
