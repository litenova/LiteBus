using LiteBus.Auditing;
using LiteBus.Auditing.Abstractions;
using LiteBus.Auditing.Storage.Sqlite;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Storage.UnitTests.Sqlite.Auditing;

/// <summary>
///     Verifies that <see cref="SqliteAuditChainStore{TDocument}.EraseAsync" /> erases headless staged-only
///     segments consistently across empty, tenant, opened-before, and attribute filters.
/// </summary>
public sealed class SqliteAuditChainStoreHeadlessEraseTests
{
    /// <summary>
    ///     Gets the UTC-second baseline used for deterministic timestamps.
    /// </summary>
    private static readonly DateTimeOffset BaseTime = DateTimeOffset.FromUnixTimeSeconds(
        DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    /// <summary>
    ///     Verifies that an empty filter erases all headless staged rows across tenants and unscoped records.
    /// </summary>
    /// <returns>A task that completes after all headless staged rows are verified erased.</returns>
    [Fact]
    public async Task EraseAsync_WithEmptyFilter_ShouldRemoveAllHeadlessStagedRows()
    {
        var database = new SqliteAuditTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = new SqliteAuditChainStore<SqliteAuditRecord>(
                    new SqliteAuditStoreRegistration(factory, options));

                await store.StageOutOfBandAsync("orders/2026/tenant-a", CreateDocument("a", "tenant-a"), CancellationToken.None)
                    .ConfigureAwait(false);
                await store.StageOutOfBandAsync("orders/2026/tenant-b", CreateDocument("b", "tenant-b"), CancellationToken.None)
                    .ConfigureAwait(false);
                await store.StageOutOfBandAsync("orders/2026", CreateDocument("unscoped", null), CancellationToken.None)
                    .ConfigureAwait(false);

                await store.EraseAsync(new AuditSegmentFilter(), CancellationToken.None).ConfigureAwait(false);

                (await CollectAsync(store.ListUnlinkedSegmentsAsync(null, CancellationToken.None))
                    .ConfigureAwait(false)).Should().BeEmpty();
            }
        }
    }

    /// <summary>
    ///     Verifies that an <see cref="AuditSegmentFilter.OpenedBefore" /> filter without a tenant erases only
    ///     headless staged rows staged before the cutoff.
    /// </summary>
    /// <returns>A task that completes after cutoff filtering of headless staged rows is verified.</returns>
    [Fact]
    public async Task EraseAsync_WithOpenedBeforeOnlyFilter_ShouldRemoveOnlyOlderHeadlessStagedRows()
    {
        var database = new SqliteAuditTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var clock = new MutableTimeProvider(BaseTime);
                var store = new SqliteAuditChainStore<SqliteAuditRecord>(
                    new SqliteAuditStoreRegistration(factory, options),
                    clock);

                await store.StageOutOfBandAsync("orders/2026/tenant-a", CreateDocument("old-a", "tenant-a"), CancellationToken.None)
                    .ConfigureAwait(false);

                clock.UtcNowValue = BaseTime.AddHours(2);
                await store.StageOutOfBandAsync("orders/2026/tenant-b", CreateDocument("new-b", "tenant-b"), CancellationToken.None)
                    .ConfigureAwait(false);

                await store.EraseAsync(
                        new AuditSegmentFilter(OpenedBefore: BaseTime.AddHours(1)),
                        CancellationToken.None)
                    .ConfigureAwait(false);

                (await CollectAsync(store.ListUnlinkedAsync("orders/2026/tenant-a", null, CancellationToken.None))
                    .ConfigureAwait(false)).Should().BeEmpty();
                var remaining = await CollectAsync(store.ListUnlinkedAsync("orders/2026/tenant-b", null, CancellationToken.None))
                    .ConfigureAwait(false);
                remaining.Select(document => document.Action).Should().Equal(["new-b"]);
            }
        }
    }

    /// <summary>
    ///     Verifies that combining <see cref="AuditSegmentFilter.TenantId" /> and
    ///     <see cref="AuditSegmentFilter.OpenedBefore" /> erases only headless staged rows matching both.
    /// </summary>
    /// <returns>A task that completes after combined tenant and cutoff filtering is verified.</returns>
    [Fact]
    public async Task EraseAsync_WithTenantAndOpenedBeforeFilter_ShouldApplyBothPredicatesToHeadlessStagedRows()
    {
        var database = new SqliteAuditTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var clock = new MutableTimeProvider(BaseTime);
                var store = new SqliteAuditChainStore<SqliteAuditRecord>(
                    new SqliteAuditStoreRegistration(factory, options),
                    clock);

                await store.StageOutOfBandAsync("seg-a-old", CreateDocument("a-old", "tenant-a"), CancellationToken.None)
                    .ConfigureAwait(false);
                await store.StageOutOfBandAsync("seg-b-old", CreateDocument("b-old", "tenant-b"), CancellationToken.None)
                    .ConfigureAwait(false);

                clock.UtcNowValue = BaseTime.AddHours(2);
                await store.StageOutOfBandAsync("seg-a-new", CreateDocument("a-new", "tenant-a"), CancellationToken.None)
                    .ConfigureAwait(false);

                await store.EraseAsync(
                        new AuditSegmentFilter(TenantId: "tenant-a", OpenedBefore: BaseTime.AddHours(1)),
                        CancellationToken.None)
                    .ConfigureAwait(false);

                (await CollectAsync(store.ListUnlinkedAsync("seg-a-old", null, CancellationToken.None))
                    .ConfigureAwait(false)).Should().BeEmpty();
                (await CollectAsync(store.ListUnlinkedAsync("seg-b-old", null, CancellationToken.None))
                    .ConfigureAwait(false)).Select(document => document.Action).Should().Equal(["b-old"]);
                (await CollectAsync(store.ListUnlinkedAsync("seg-a-new", null, CancellationToken.None))
                    .ConfigureAwait(false)).Select(document => document.Action).Should().Equal(["a-new"]);
            }
        }
    }

    /// <summary>
    ///     Verifies that a filter with attributes never erases headless staged rows because attributes live on heads.
    /// </summary>
    /// <returns>A task that completes after headless staged rows are verified preserved.</returns>
    [Fact]
    public async Task EraseAsync_WithAttributeFilter_ShouldPreserveHeadlessStagedRows()
    {
        var database = new SqliteAuditTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = new SqliteAuditChainStore<SqliteAuditRecord>(
                    new SqliteAuditStoreRegistration(factory, options));

                await store.StageOutOfBandAsync("seg-headless", CreateDocument("headless", "tenant-a"), CancellationToken.None)
                    .ConfigureAwait(false);

                await store.EraseAsync(
                        new AuditSegmentFilter(
                            TenantId: "tenant-a",
                            Attributes: new Dictionary<string, string>(StringComparer.Ordinal) { ["category"] = "orders" }),
                        CancellationToken.None)
                    .ConfigureAwait(false);

                var remaining = await CollectAsync(store.ListUnlinkedAsync("seg-headless", null, CancellationToken.None))
                    .ConfigureAwait(false);
                remaining.Select(document => document.Action).Should().Equal(["headless"]);
            }
        }
    }

    /// <summary>
    ///     Verifies that an opened-before filter leaves staged rows of a headed segment intact when the head
    ///     opened at or after the cutoff, even if the staged row was staged before the cutoff.
    /// </summary>
    /// <returns>A task that completes after the headed segment and its staged row remain intact.</returns>
    [Fact]
    public async Task EraseAsync_WithOpenedBeforeFilter_ShouldPreserveStagedRowWhenHeadOpenedAfterCutoff()
    {
        var database = new SqliteAuditTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var clock = new MutableTimeProvider(BaseTime);
                var store = new SqliteAuditChainStore<SqliteAuditRecord>(
                    new SqliteAuditStoreRegistration(factory, options),
                    clock);

                const string segment = "headed-later";
                var headOpenedAt = BaseTime.AddDays(1);
                var info = new AuditSegmentInfo(
                    segment,
                    "tenant-a",
                    new Dictionary<string, string>(StringComparer.Ordinal),
                    headOpenedAt);
                var expected = new AuditSegmentHead(info, 0, null, 0, null, null, false, 0);
                var linked = CreateDocument("linked", "tenant-a");
                linked.Segment = segment;
                linked.Sequence = 1;
                linked.Hash = "hash-1";
                linked.HashScheme = AuditHashChainOptions.DefaultSchemeName;
                var updated = new AuditSegmentHead(info, 1, linked.Hash, 1, null, null, false, 1);

                await store.AppendAsync(segment, expected, [linked], updated, CancellationToken.None)
                    .ConfigureAwait(false);
                await store.StageOutOfBandAsync(segment, CreateDocument("staged-early", "tenant-a"), CancellationToken.None)
                    .ConfigureAwait(false);

                await store.EraseAsync(
                        new AuditSegmentFilter(OpenedBefore: BaseTime.AddHours(12)),
                        CancellationToken.None)
                    .ConfigureAwait(false);

                (await store.ReadHeadAsync(segment, CancellationToken.None).ConfigureAwait(false)).Should().NotBeNull();
                var remaining = await CollectAsync(store.ListUnlinkedAsync(segment, null, CancellationToken.None))
                    .ConfigureAwait(false);
                remaining.Select(document => document.Action).Should().Equal(["staged-early"]);
            }
        }
    }

    /// <summary>
    ///     Creates one unlinked SQLite audit document carrying a marker and optional tenant.
    /// </summary>
    /// <param name="marker">The marker stored in the action field.</param>
    /// <param name="tenantId">The optional tenant identifier.</param>
    /// <returns>The unlinked document.</returns>
    private static SqliteAuditRecord CreateDocument(string marker, string? tenantId)
    {
        return new SqliteAuditRecord
        {
            Id = Guid.NewGuid(),
            Action = marker,
            ActorId = "actor-" + marker,
            ActorDisplayName = "display-" + marker,
            TargetId = "target-" + marker,
            Outcome = AuditOutcome.Succeeded,
            OccurredAt = BaseTime,
            TenantId = tenantId
        };
    }

    /// <summary>
    ///     Collects an asynchronous sequence into a list.
    /// </summary>
    /// <typeparam name="T">The item type.</typeparam>
    /// <param name="source">The sequence to collect.</param>
    /// <returns>The collected items.</returns>
    private static async Task<List<T>> CollectAsync<T>(IAsyncEnumerable<T> source)
    {
        List<T> items = [];

        await foreach (var item in source.ConfigureAwait(false))
        {
            items.Add(item);
        }

        return items;
    }

    /// <summary>
    ///     A <see cref="TimeProvider" /> whose current instant a test can advance explicitly.
    /// </summary>
    private sealed class MutableTimeProvider : TimeProvider
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="MutableTimeProvider" /> class.
        /// </summary>
        /// <param name="utcNow">The initial current instant.</param>
        public MutableTimeProvider(DateTimeOffset utcNow)
        {
            UtcNowValue = utcNow;
        }

        /// <summary>
        ///     Gets or sets the current instant reported by this clock.
        /// </summary>
        public DateTimeOffset UtcNowValue { get; set; }

        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow()
        {
            return UtcNowValue;
        }
    }
}
