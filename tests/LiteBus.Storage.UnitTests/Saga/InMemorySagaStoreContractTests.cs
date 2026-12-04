using LiteBus.Saga.Abstractions;
using LiteBus.Storage.Testing;

namespace LiteBus.Storage.UnitTests.Saga;

/// <summary>
///     Runs the shared saga store contracts against the in-memory saga store.
/// </summary>
public sealed class InMemorySagaStoreContractTests : SagaStoreContractTests
{
    /// <summary>
    ///     Creates a saga store isolated for one test case.
    /// </summary>
    /// <returns>The store under test, starting empty.</returns>
    protected override ISagaStore CreateStore()
    {
        return new InMemorySagaStore(new SystemTextJsonMessageSerializer());
    }
}
