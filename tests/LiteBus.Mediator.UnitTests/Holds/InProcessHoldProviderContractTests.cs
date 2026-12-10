using LiteBus.Messaging.Holds;
using LiteBus.Storage.Testing;

namespace LiteBus.Mediator.UnitTests.Holds;

/// <summary>
///     Runs the shared hold provider contracts against the in-process hold provider.
/// </summary>
public sealed class InProcessHoldProviderContractTests : HoldProviderContractTests
{
    /// <summary>
    ///     The provider shared by every client of one test case, so clients contend on the same gates.
    /// </summary>
    private readonly InProcessHoldProvider _provider = new();

    /// <inheritdoc />
    protected override Task<HoldClient> CreateClientAsync()
    {
        return Task.FromResult(CreateHoldClient(_provider, static () => ValueTask.CompletedTask));
    }
}
