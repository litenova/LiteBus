using LiteBus.Commands.Recurring;
using LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace LiteBus.Storage.IntegrationTests.EntityFrameworkCore.Recurring;

/// <summary>
///     Verifies SQLite WAL lease contention and the in-memory fallback of the Entity Framework Core recurring stores.
/// </summary>
public sealed class EfCoreRecurringSqliteContentionAndInMemoryTests : IClassFixture<RecurringSqliteWalFixture>
{
    /// <summary>
    ///     The fixture that owns the isolated database file.
    /// </summary>
    private readonly RecurringSqliteWalFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreRecurringSqliteContentionAndInMemoryTests" /> class.
    /// </summary>
    /// <param name="fixture">The SQLite fixture.</param>
    public EfCoreRecurringSqliteContentionAndInMemoryTests(RecurringSqliteWalFixture fixture)
    {
        _fixture = fixture;
    }

    /// <summary>
    ///     Confirms concurrent SQLite workers cannot both acquire the same named lease.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task TryAcquireAsync_WhenWorkersRace_ShouldGrantExactlyOneLease()
    {
        await _fixture.ResetOccurrencesAsync().ConfigureAwait(false);

        var options = RecurringSqliteWalFixture.StoreOptions();
        var leaseName = "race-" + Guid.NewGuid().ToString("N");
        var leases = Enumerable.Range(0, 3)
            .Select(_ => new EfCoreRecurringCommandLease<IntegrationRecurringDbContext>(
                token => Task.FromResult(_fixture.CreateContext(options)),
                options))
            .ToArray();

        var handles = await Task.WhenAll(
                leases.Select(lease => lease.TryAcquireAsync(leaseName, CancellationToken.None)))
            .ConfigureAwait(false);

        handles.Count(handle => handle is not null).Should().Be(1);

        foreach (var handle in handles)
        {
            if (handle is not null)
            {
                await using var configuredHandle = handle.ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Confirms the in-memory occurrence store records, rejects duplicates, and reads the latest occurrence back.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task TryRecordAsync_WithInMemoryProvider_ShouldRoundTripAndRejectDuplicate()
    {
        var databaseName = $"litebus-ef-recurring-{Guid.NewGuid():N}";
        var options = CreateInMemoryOptions();
        var setupContext = CreateInMemoryContext(databaseName, options);
        await using (setupContext.ConfigureAwait(false))
        {
            await setupContext.Database.EnsureCreatedAsync().ConfigureAwait(false);
        }

        var store = new EfCoreRecurringOccurrenceStore<IntegrationRecurringDbContext>(
            _ => Task.FromResult(CreateInMemoryContext(databaseName, options)),
            options);

        var scheduledAt = DateTimeOffset.UtcNow;
        var occurrence = new RecurringOccurrence("close-carts", "acme", "occurrence-1", scheduledAt, scheduledAt.AddMinutes(1));

        (await store.TryRecordAsync(occurrence, CancellationToken.None).ConfigureAwait(false)).Should().BeTrue();
        (await store.TryRecordAsync(occurrence, CancellationToken.None).ConfigureAwait(false)).Should().BeFalse();
        (await store.GetLastAsync("close-carts", "acme", CancellationToken.None).ConfigureAwait(false)).Should().Be(occurrence);
    }

    /// <summary>
    ///     Confirms an in-memory lease can be acquired, blocks a second holder, and is released on disposal.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task TryAcquireAsync_WithInMemoryProvider_ShouldReleaseOnDisposal()
    {
        var databaseName = $"litebus-ef-recurring-lease-{Guid.NewGuid():N}";
        var options = CreateInMemoryOptions();
        var leaseName = "memory-lease-" + Guid.NewGuid().ToString("N");

        var first = new EfCoreRecurringCommandLease<IntegrationRecurringDbContext>(
            token => Task.FromResult(CreateInMemoryContext(databaseName, options)),
            options);
        var second = new EfCoreRecurringCommandLease<IntegrationRecurringDbContext>(
            token => Task.FromResult(CreateInMemoryContext(databaseName, options)),
            options);

        var handle = await first.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
        handle.Should().NotBeNull();

        await using (handle!.ConfigureAwait(false))
        {
            (await second.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false)).Should().BeNull();
        }

        var reacquired = await second.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
        reacquired.Should().NotBeNull();
        await using var configuredReacquired = reacquired!.ConfigureAwait(false);
    }

    /// <summary>
    ///     Creates the options used by the in-memory fallback tests.
    /// </summary>
    /// <returns>The recurring lease options.</returns>
    private static EntityFrameworkCoreRecurringLeaseOptions CreateInMemoryOptions()
    {
        return new EntityFrameworkCoreRecurringLeaseOptions
        {
            TableName = "recurring_leases_ef_memory_tests",
            OccurrenceTableName = "recurring_occurrences_ef_memory_tests",
            Provider = EfCoreStorageProvider.InMemory
        };
    }

    /// <summary>
    ///     Creates an in-memory context with an isolated model cache key.
    /// </summary>
    /// <param name="databaseName">The in-memory database name.</param>
    /// <param name="options">The recurring lease options that describe the model.</param>
    /// <returns>The configured context.</returns>
    private static IntegrationRecurringDbContext CreateInMemoryContext(
        string databaseName,
        EntityFrameworkCoreRecurringLeaseOptions options)
    {
        var builder = new DbContextOptionsBuilder<IntegrationRecurringDbContext>()
            .UseInMemoryDatabase(databaseName)
            .ReplaceService<IModelCacheKeyFactory, IntegrationRecurringDbContext.ModelCacheKeyFactory>();

        return new IntegrationRecurringDbContext(builder.Options, options, EfCoreStorageProvider.InMemory);
    }
}
