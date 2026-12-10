using LiteBus.Commands.Recurring;

namespace LiteBus.Storage.Testing;

/// <summary>
///     Shared contract tests for recurring occurrence store implementations.
/// </summary>
public abstract class RecurringOccurrenceStoreContractTests
{
    /// <summary>
    ///     Gets the UTC timestamp used as the baseline for occurrence scheduling assertions.
    /// </summary>
    private static readonly DateTimeOffset BaseTime = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    /// <summary>
    ///     Creates a recurring occurrence store isolated for one test case.
    /// </summary>
    /// <returns>The store under test, starting empty.</returns>
    protected abstract IRecurringOccurrenceStore CreateStore();

    /// <summary>
    ///     Verifies that a new occurrence is recorded and can be read back.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task TryRecordAsync_WhenKeyIsNew_ShouldRecordAndRoundTripOccurrence()
    {
        var store = CreateStore();
        try
        {
            var occurrence = CreateOccurrence("close-carts", "acme", "occurrence-1", BaseTime);

            var recorded = await store.TryRecordAsync(occurrence, CancellationToken.None).ConfigureAwait(false);
            var last = await store.GetLastAsync("close-carts", "acme", CancellationToken.None).ConfigureAwait(false);

            recorded.Should().BeTrue();
            last.Should().Be(occurrence);
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that a duplicate occurrence key is rejected without replacing the first row.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task TryRecordAsync_WhenKeyExists_ShouldReturnFalseAndKeepFirstOccurrence()
    {
        var store = CreateStore();
        try
        {
            var first = CreateOccurrence("close-carts", "acme", "shared-key", BaseTime);
            var duplicate = first with { ScheduledAt = BaseTime.AddDays(1), RecordedAt = BaseTime.AddDays(1) };

            var firstRecorded = await store.TryRecordAsync(first, CancellationToken.None).ConfigureAwait(false);
            var duplicateRecorded = await store.TryRecordAsync(duplicate, CancellationToken.None).ConfigureAwait(false);
            var last = await store.GetLastAsync("close-carts", "acme", CancellationToken.None).ConfigureAwait(false);

            firstRecorded.Should().BeTrue();
            duplicateRecorded.Should().BeFalse();
            last.Should().Be(first);
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that an occurrence key repeated by another tenant is still a duplicate.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task TryRecordAsync_WhenKeyRepeatsAcrossTenants_ShouldReturnFalse()
    {
        var store = CreateStore();
        try
        {
            var first = CreateOccurrence("close-carts", "acme", "shared-key", BaseTime);
            var otherTenant = CreateOccurrence("close-carts", "globex", "shared-key", BaseTime.AddMinutes(1));

            var firstRecorded = await store.TryRecordAsync(first, CancellationToken.None).ConfigureAwait(false);
            var otherTenantRecorded = await store.TryRecordAsync(otherTenant, CancellationToken.None).ConfigureAwait(false);
            var otherTenantLast = await store.GetLastAsync("close-carts", "globex", CancellationToken.None).ConfigureAwait(false);

            firstRecorded.Should().BeTrue();
            otherTenantRecorded.Should().BeFalse();
            otherTenantLast.Should().BeNull();
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that unscoped and explicitly tenant-scoped occurrence histories stay isolated.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task GetLastAsync_ShouldIsolateNullAndExplicitTenants()
    {
        var store = CreateStore();
        try
        {
            var unscoped = CreateOccurrence("close-carts", null, "unscoped-key", BaseTime);
            var tenantA = CreateOccurrence("close-carts", "tenant-a", "tenant-a-key", BaseTime.AddMinutes(1));
            var tenantB = CreateOccurrence("close-carts", "tenant-b", "tenant-b-key", BaseTime.AddMinutes(2));

            (await store.TryRecordAsync(unscoped, CancellationToken.None).ConfigureAwait(false)).Should().BeTrue();
            (await store.TryRecordAsync(tenantA, CancellationToken.None).ConfigureAwait(false)).Should().BeTrue();
            (await store.TryRecordAsync(tenantB, CancellationToken.None).ConfigureAwait(false)).Should().BeTrue();

            var unscopedLast = await store.GetLastAsync("close-carts", null, CancellationToken.None).ConfigureAwait(false);
            var tenantALast = await store.GetLastAsync("close-carts", "tenant-a", CancellationToken.None).ConfigureAwait(false);
            var tenantBLast = await store.GetLastAsync("close-carts", "tenant-b", CancellationToken.None).ConfigureAwait(false);

            unscopedLast.Should().Be(unscoped);
            tenantALast.Should().Be(tenantA);
            tenantBLast.Should().Be(tenantB);
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that distinct occurrence keys succeed independently and reads return the latest scheduled one.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task TryRecordAsync_WhenKeysDiffer_ShouldRecordEachOccurrenceIndependently()
    {
        var store = CreateStore();
        try
        {
            var earliest = CreateOccurrence("close-carts", "acme", "occurrence-1", BaseTime);
            var latest = CreateOccurrence("close-carts", "acme", "occurrence-2", BaseTime.AddDays(1));

            var latestRecorded = await store.TryRecordAsync(latest, CancellationToken.None).ConfigureAwait(false);
            var earliestRecorded = await store.TryRecordAsync(earliest, CancellationToken.None).ConfigureAwait(false);
            var last = await store.GetLastAsync("close-carts", "acme", CancellationToken.None).ConfigureAwait(false);

            latestRecorded.Should().BeTrue();
            earliestRecorded.Should().BeTrue();
            last.Should().Be(latest);
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Builds one occurrence with a recording timestamp one minute after its scheduled timestamp.
    /// </summary>
    /// <param name="loopName">The recurring loop name.</param>
    /// <param name="tenantId">The tenant identifier, or <see langword="null" /> for an unscoped occurrence.</param>
    /// <param name="occurrenceKey">The stable occurrence key.</param>
    /// <param name="scheduledAt">The scheduled instant.</param>
    /// <returns>The occurrence to record.</returns>
    private static RecurringOccurrence CreateOccurrence(
        string loopName,
        string? tenantId,
        string occurrenceKey,
        DateTimeOffset scheduledAt)
    {
        return new RecurringOccurrence(loopName, tenantId, occurrenceKey, scheduledAt, scheduledAt.AddMinutes(1));
    }
}
