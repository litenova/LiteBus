using LiteBus.Commands.Storage.EntityFrameworkCore;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.Testing;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.IntegrationTests.EntityFrameworkCore.Commands;

/// <summary>
///     Runs the shared idempotency store contracts against the Entity Framework Core adapter with file-backed SQLite WAL.
/// </summary>
public sealed class EfCoreIdempotencyStoreSqliteContractTests : IdempotencyStoreContractTests,
    IClassFixture<CommandsSqliteWalFixture>
{
    /// <summary>
    ///     The fixture that owns the isolated database file.
    /// </summary>
    private readonly CommandsSqliteWalFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreIdempotencyStoreSqliteContractTests" /> class.
    /// </summary>
    /// <param name="fixture">The SQLite fixture.</param>
    public EfCoreIdempotencyStoreSqliteContractTests(CommandsSqliteWalFixture fixture)
    {
        _fixture = fixture;
    }

    /// <inheritdoc />
    protected override IIdempotencyStore CreateStore()
    {
        _fixture.ResetAsync().GetAwaiter().GetResult();
        return new EfCoreIdempotencyStore<IntegrationIdempotencyDbContext>(
            new CommandsSqliteWalFixture.TestContextFactory(_fixture));
    }

    /// <inheritdoc />
    protected override async Task ExpireClaimAsync(string key, CancellationToken cancellationToken)
    {
        var context = _fixture.CreateContext();
        await using (context.ConfigureAwait(false))
        {
            await context.IdempotencyRecords
                .Where(record => record.IdempotencyKey == key)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(
                        record => record.ClaimedAt,
                        DateTimeOffset.UtcNow.AddMinutes(-10)),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
