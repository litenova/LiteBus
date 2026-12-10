using LiteBus.Projections;
using LiteBus.Projections.Abstractions;
using LiteBus.Storage.Testing;

namespace LiteBus.Mediator.UnitTests.Projections;

/// <summary>
///     Runs the shared projection store contracts against the in-memory projection store.
/// </summary>
public sealed class InMemoryProjectionStoreContractTests : ProjectionStoreContractTests
{
    /// <summary>
    ///     The store backing the runner created for the current test case.
    /// </summary>
    private InMemoryProjectionStore store = new();

    /// <inheritdoc />
    protected override IProjectionTransactionRunner CreateRunner()
    {
        store = new InMemoryProjectionStore();
        return new InMemoryProjectionRunner(store);
    }

    /// <inheritdoc />
    protected override Task<ContractReadModel?> LoadAsync(string key)
    {
        return Task.FromResult(store.Load<ContractReadModel, string>(key));
    }
}
