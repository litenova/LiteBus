using LiteBus.Commands.Recurring;
using LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;
using LiteBus.Storage.Testing;

namespace LiteBus.Storage.IntegrationTests.EntityFrameworkCore.Recurring;

/// <summary>
///     Runs the shared recurring occurrence store contracts against the Entity Framework Core adapter with SQLite WAL.
/// </summary>
public sealed class EfCoreRecurringOccurrenceStoreSqliteContractTests : RecurringOccurrenceStoreContractTests,
    IClassFixture<RecurringSqliteWalFixture>
{
    /// <summary>
    ///     The fixture that owns the isolated database file.
    /// </summary>
    private readonly RecurringSqliteWalFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreRecurringOccurrenceStoreSqliteContractTests" /> class.
    /// </summary>
    /// <param name="fixture">The SQLite fixture.</param>
    public EfCoreRecurringOccurrenceStoreSqliteContractTests(RecurringSqliteWalFixture fixture)
    {
        _fixture = fixture;
    }

    /// <inheritdoc />
    protected override IRecurringOccurrenceStore CreateStore()
    {
        _fixture.ResetOccurrencesAsync().GetAwaiter().GetResult();
        var options = RecurringSqliteWalFixture.StoreOptions();

        return new EfCoreRecurringOccurrenceStore<IntegrationRecurringDbContext>(
            token => Task.FromResult(_fixture.CreateContext(options)),
            options);
    }
}
