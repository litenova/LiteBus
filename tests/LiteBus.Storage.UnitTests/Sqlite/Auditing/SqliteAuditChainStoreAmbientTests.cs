using LiteBus.Auditing;
using LiteBus.Auditing.Abstractions;
using LiteBus.Auditing.Storage.Sqlite;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Storage.UnitTests.Sqlite.Auditing;

/// <summary>
///     Verifies SQLite audit segment reads across sequence gaps, tenant erasure predicate scope, and enlistment
///     in an active ambient SQLite transaction.
/// </summary>
public sealed class SqliteAuditChainStoreAmbientTests
{
    /// <summary>
    ///     Gets the UTC-second baseline used for deterministic audit timestamps.
    /// </summary>
    private static readonly DateTimeOffset BaseTime = DateTimeOffset.FromUnixTimeSeconds(
        DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    /// <summary>
    ///     Verifies that a segment read returns records after a sequence gap wider than one page, with and
    ///     without an upper sequence bound.
    /// </summary>
    /// <returns>A task that completes when both documents are read across the gap.</returns>
    [Fact]
    public async Task ReadSegmentAsync_WhenSequenceGapExceedsOnePage_ShouldReturnRecordsAfterTheGap()
    {
        var database = new SqliteAuditTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                const string segment = "gap-segment";

                await AppendLinkedAsync(store, segment, "tenant-a", new Dictionary<string, string>(StringComparer.Ordinal), BaseTime, "first", 1, 0, 0)
                    .ConfigureAwait(false);
                await AppendLinkedAsync(store, segment, "tenant-a", new Dictionary<string, string>(StringComparer.Ordinal), BaseTime, "after-gap", 5000, 1, 1)
                    .ConfigureAwait(false);

                var unbounded = await CollectAsync(
                        store.ReadSegmentAsync(segment, 1, null, CancellationToken.None))
                    .ConfigureAwait(false);
                unbounded.Select(document => document.Sequence).Should().Equal([1, 5000]);
                unbounded.Select(document => document.Action).Should().Equal(["first", "after-gap"]);

                var bounded = await CollectAsync(
                        store.ReadSegmentAsync(segment, 1, 6000, CancellationToken.None))
                    .ConfigureAwait(false);
                bounded.Select(document => document.Sequence).Should().Equal([1, 5000]);

                var fromGap = await CollectAsync(
                        store.ReadSegmentAsync(segment, 2, 6000, CancellationToken.None))
                    .ConfigureAwait(false);
                fromGap.Select(document => document.Sequence).Should().Equal([5000]);
            }
        }
    }

    /// <summary>
    ///     Verifies that tenant erasure with a non-matching attribute leaves staged rows of a headed segment
    ///     outside the matched filter intact.
    /// </summary>
    /// <returns>A task that completes when the non-matching segment keeps its head and staged row.</returns>
    [Fact]
    public async Task EraseAsync_WhenTenantFilterCarriesNonMatchingAttribute_ShouldPreserveStagedRowsOfNonMatchingSegment()
    {
        var database = new SqliteAuditTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);

                await SeedHeadedSegmentAsync(
                        store, "segment-eu", "tenant-a", new Dictionary<string, string> { ["region"] = "eu" }, BaseTime, "eu-staged")
                    .ConfigureAwait(false);
                await SeedHeadedSegmentAsync(
                        store, "segment-us", "tenant-a", new Dictionary<string, string> { ["region"] = "us" }, BaseTime, "us-staged")
                    .ConfigureAwait(false);

                var filter = new AuditSegmentFilter(
                    TenantId: "tenant-a",
                    Attributes: new Dictionary<string, string> { ["region"] = "eu" });
                await store.EraseAsync(filter, CancellationToken.None).ConfigureAwait(false);

                (await store.ReadHeadAsync("segment-eu", CancellationToken.None).ConfigureAwait(false))
                    .Should().BeNull();
                (await CollectAsync(store.ListUnlinkedAsync("segment-eu", null, CancellationToken.None))
                    .ConfigureAwait(false)).Should().BeEmpty();

                (await store.ReadHeadAsync("segment-us", CancellationToken.None).ConfigureAwait(false))
                    .Should().NotBeNull();
                var remaining = await CollectAsync(store.ListUnlinkedAsync("segment-us", null, CancellationToken.None))
                    .ConfigureAwait(false);
                remaining.Select(document => document.Action).Should().Equal(["us-staged"]);
            }
        }
    }

    /// <summary>
    ///     Verifies that tenant erasure with an opened-before cutoff leaves staged rows of a headed segment
    ///     opened after the cutoff intact.
    /// </summary>
    /// <returns>A task that completes when the later-opened segment keeps its head and staged row.</returns>
    [Fact]
    public async Task EraseAsync_WhenTenantFilterCarriesOpenedBeforeCutoff_ShouldPreserveStagedRowsOfLaterSegment()
    {
        var database = new SqliteAuditTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);

                await SeedHeadedSegmentAsync(
                        store, "segment-early", "tenant-a", new Dictionary<string, string>(StringComparer.Ordinal), BaseTime, "early-staged")
                    .ConfigureAwait(false);
                await SeedHeadedSegmentAsync(
                        store, "segment-late", "tenant-a", new Dictionary<string, string>(StringComparer.Ordinal), BaseTime.AddDays(1), "late-staged")
                    .ConfigureAwait(false);

                var filter = new AuditSegmentFilter(
                    TenantId: "tenant-a",
                    OpenedBefore: BaseTime.AddHours(12));
                await store.EraseAsync(filter, CancellationToken.None).ConfigureAwait(false);

                (await store.ReadHeadAsync("segment-early", CancellationToken.None).ConfigureAwait(false))
                    .Should().BeNull();

                (await store.ReadHeadAsync("segment-late", CancellationToken.None).ConfigureAwait(false))
                    .Should().NotBeNull();
                var remaining = await CollectAsync(store.ListUnlinkedAsync("segment-late", null, CancellationToken.None))
                    .ConfigureAwait(false);
                remaining.Select(document => document.Action).Should().Equal(["late-staged"]);
            }
        }
    }

    /// <summary>
    ///     Verifies that erasure inside an active ambient transaction enlisted on the ambient connection completes
    ///     without waiting for the ambient write lock and commits with the caller transaction.
    /// </summary>
    /// <returns>A task that completes when the segment is erased inside and after the ambient transaction.</returns>
    [Fact]
    public async Task EraseAsync_WhenAmbientTransactionIsActive_ShouldEnlistWithoutDeadlock()
    {
        var database = new SqliteAuditTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory(SqliteAuditTestDatabase.CreateWriteGatedPragmas());
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                await SeedHeadedSegmentAsync(
                        store, "segment-ambient", "tenant-a", new Dictionary<string, string>(StringComparer.Ordinal), BaseTime, "ambient-staged")
                    .ConfigureAwait(false);

                var unitOfWork = new SqliteUnitOfWork(factory);
                await using (unitOfWork.ConfigureAwait(false))
                {
                    await unitOfWork.BeginAsync().ConfigureAwait(false);

                    await store.EraseAsync(new AuditSegmentFilter(TenantId: "tenant-a"), CancellationToken.None)
                        .AsTask()
                        .WaitAsync(TimeSpan.FromSeconds(5))
                        .ConfigureAwait(false);

                    (await store.ReadHeadAsync("segment-ambient", CancellationToken.None).ConfigureAwait(false))
                        .Should().BeNull();

                    await unitOfWork.CommitAsync().ConfigureAwait(false);
                }

                (await store.ReadHeadAsync("segment-ambient", CancellationToken.None).ConfigureAwait(false))
                    .Should().BeNull();
            }
        }
    }

    /// <summary>
    ///     Verifies that expiry inside an active ambient transaction enlists on the ambient connection and
    ///     commits with the caller transaction.
    /// </summary>
    /// <returns>A task that completes when the segment expires inside the ambient transaction.</returns>
    [Fact]
    public async Task ExpireAsync_WhenAmbientTransactionIsActive_ShouldEnlistWithoutDeadlock()
    {
        var database = new SqliteAuditTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory(SqliteAuditTestDatabase.CreateWriteGatedPragmas());
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                await AppendLinkedAsync(store, "segment-expire", "tenant-a", new Dictionary<string, string>(StringComparer.Ordinal), BaseTime, "linked", 1, 0, 0)
                    .ConfigureAwait(false);

                var unitOfWork = new SqliteUnitOfWork(factory);
                await using (unitOfWork.ConfigureAwait(false))
                {
                    await unitOfWork.BeginAsync().ConfigureAwait(false);

                    await store.ExpireAsync("segment-expire", CancellationToken.None)
                        .AsTask()
                        .WaitAsync(TimeSpan.FromSeconds(5))
                        .ConfigureAwait(false);

                    await unitOfWork.CommitAsync().ConfigureAwait(false);
                }

                var head = await store.ReadHeadAsync("segment-expire", CancellationToken.None).ConfigureAwait(false);
                head.Should().NotBeNull();
                head!.Expired.Should().BeTrue();
                (await CollectAsync(store.ReadSegmentAsync("segment-expire", 1, null, CancellationToken.None))
                    .ConfigureAwait(false)).Should().BeEmpty();
            }
        }
    }

    /// <summary>
    ///     Verifies that an append inside an active ambient transaction is visible to reads on the ambient
    ///     connection before commit and disappears when the caller rolls back.
    /// </summary>
    /// <returns>A task that completes when the enlisted append is read inside and rolled back.</returns>
    [Fact]
    public async Task AppendAsync_WhenAmbientTransactionIsActive_ShouldBeVisibleInsideAndRollbackWithIt()
    {
        var database = new SqliteAuditTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory(SqliteAuditTestDatabase.CreateWriteGatedPragmas());
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);

                var unitOfWork = new SqliteUnitOfWork(factory);
                await using (unitOfWork.ConfigureAwait(false))
                {
                    await unitOfWork.BeginAsync().ConfigureAwait(false);

                    await AppendLinkedAsync(store, "segment-rollback", "tenant-a", new Dictionary<string, string>(StringComparer.Ordinal), BaseTime, "inside-tx", 1, 0, 0)
                        .AsTask()
                        .WaitAsync(TimeSpan.FromSeconds(5))
                        .ConfigureAwait(false);

                    var insideHead = await store
                        .ReadHeadAsync("segment-rollback", CancellationToken.None)
                        .AsTask()
                        .WaitAsync(TimeSpan.FromSeconds(5))
                        .ConfigureAwait(false);
                    insideHead.Should().NotBeNull();
                    insideHead!.Version.Should().Be(1);

                    await unitOfWork.RollbackAsync().ConfigureAwait(false);
                }

                (await store.ReadHeadAsync("segment-rollback", CancellationToken.None).ConfigureAwait(false))
                    .Should().BeNull();
            }
        }
    }

    /// <summary>
    ///     Creates a closed SQLite chain store for direct operations.
    /// </summary>
    /// <param name="factory">The connection factory.</param>
    /// <param name="options">The audit table options.</param>
    /// <returns>The chain store under test.</returns>
    private static SqliteAuditChainStore<SqliteAuditRecord> CreateStore(
        SqliteConnectionFactory factory,
        SqliteAuditStoreOptions options)
    {
        return new SqliteAuditChainStore<SqliteAuditRecord>(new SqliteAuditStoreRegistration(factory, options));
    }

    /// <summary>
    ///     Creates one unlinked SQLite audit document carrying a marker and optional tenant.
    /// </summary>
    /// <param name="marker">The marker stored in the action field.</param>
    /// <param name="tenantId">The optional tenant identifier.</param>
    /// <returns>The unlinked document.</returns>
    private static SqliteAuditRecord CreateDocument(string marker, string? tenantId = null)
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
    ///     Appends one linked document at an explicit sequence and head version.
    /// </summary>
    /// <param name="store">The chain store.</param>
    /// <param name="segment">The segment key.</param>
    /// <param name="tenantId">The segment tenant.</param>
    /// <param name="attributes">The segment attributes.</param>
    /// <param name="openedAt">The segment opened time.</param>
    /// <param name="marker">The document marker.</param>
    /// <param name="sequence">The document sequence inside the segment.</param>
    /// <param name="expectedVersion">The head version the append expects.</param>
    /// <param name="documentCount">The document count after the append.</param>
    /// <returns>A task that completes after the append commits.</returns>
    private static async ValueTask AppendLinkedAsync(
        SqliteAuditChainStore<SqliteAuditRecord> store,
        string segment,
        string tenantId,
        IReadOnlyDictionary<string, string> attributes,
        DateTimeOffset openedAt,
        string marker,
        long sequence,
        long expectedVersion,
        long documentCount)
    {
        var info = new AuditSegmentInfo(segment, tenantId, attributes, openedAt);
        var expected = new AuditSegmentHead(info, expectedVersion == 0 ? 0 : sequence - 1, null, documentCount, null, null, false, expectedVersion);
        var document = CreateDocument(marker, tenantId);
        document.Segment = segment;
        document.Sequence = sequence;
        document.PreviousHash = sequence == 1 ? null : "hash-previous";
        document.Hash = "hash-" + marker;
        document.HashScheme = AuditHashChainOptions.DefaultSchemeName;
        var updated = new AuditSegmentHead(
            info,
            sequence,
            document.Hash,
            documentCount + 1,
            null,
            null,
            false,
            expectedVersion + 1);

        await store.AppendAsync(segment, expected, [document], updated, CancellationToken.None)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Creates a headed segment with one linked document and one staged document for erasure tests.
    /// </summary>
    /// <param name="store">The chain store.</param>
    /// <param name="segment">The segment key.</param>
    /// <param name="tenantId">The segment tenant.</param>
    /// <param name="attributes">The segment attributes.</param>
    /// <param name="openedAt">The segment opened time.</param>
    /// <param name="stagedMarker">The staged document marker.</param>
    /// <returns>A task that completes after the head and staged row exist.</returns>
    private static async Task SeedHeadedSegmentAsync(
        SqliteAuditChainStore<SqliteAuditRecord> store,
        string segment,
        string tenantId,
        IReadOnlyDictionary<string, string> attributes,
        DateTimeOffset openedAt,
        string stagedMarker)
    {
        await AppendLinkedAsync(store, segment, tenantId, attributes, openedAt, "linked-" + stagedMarker, 1, 0, 0)
            .ConfigureAwait(false);
        await store.StageOutOfBandAsync(segment, CreateDocument(stagedMarker, tenantId), CancellationToken.None)
            .ConfigureAwait(false);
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
}
