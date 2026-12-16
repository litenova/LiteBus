using LiteBus.Auditing;
using LiteBus.Auditing.Abstractions;
using LiteBus.Auditing.Storage.Sqlite;
using LiteBus.Storage.IntegrationTests.Sqlite.Commands;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Auditing;

/// <summary>
///     Verifies SQLite audit trail composition, WAL durability, JSON filters, erasure, and append-only triggers.
/// </summary>
public sealed class SqliteAuditTrailAndWalTests
{
    /// <summary>
    ///     Gets the UTC-second baseline used for deterministic audit timestamps.
    /// </summary>
    private static readonly DateTimeOffset BaseTime = DateTimeOffset.FromUnixTimeSeconds(
        DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    /// <summary>
    ///     Verifies that UseSqliteStore closes the trail and chain store over the SQLite document and writes through them.
    /// </summary>
    /// <returns>A task that completes after a record written through the resolved trail is read back.</returns>
    [Fact]
    public async Task UseSqliteStore_ShouldRegisterAndWriteThroughTheSqliteAuditTrail()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var provider = BuildProvider(factory, options);
                await using (provider.ConfigureAwait(false))
                {
                    using var scope = provider.CreateScope();
                    var trail = scope.ServiceProvider.GetRequiredService<IAuditTrail>();
                    var store = scope.ServiceProvider.GetRequiredService<IAuditChainStore<SqliteAuditRecord>>();
                    var auditingOptions = scope.ServiceProvider.GetRequiredService<AuditingOptions>();
                    var registration = scope.ServiceProvider.GetRequiredService<SqliteAuditStoreRegistration>();

                    trail.Should().NotBeNull();
                    auditingOptions.TrailType.Should().Be(typeof(SqliteAuditTrail<>));
                    store.Should().BeOfType<SqliteAuditChainStore<SqliteAuditRecord>>();
                    registration.ConnectionFactory.Should().BeSameAs(factory);
                    registration.Options.Should().BeSameAs(options);

                    var record = CreateRecord("di-write", AuditOutcome.Succeeded, "tenant-a");
                    await trail.WriteAsync(record).ConfigureAwait(false);

                    var stored = await FindUnlinkedAsync(store, record).ConfigureAwait(false);
                    stored.Should().NotBeNull();
                    stored!.Id.Should().Be(record.Id);
                    stored.Action.Should().Be(record.Action);
                    stored.Outcome.Should().Be(AuditOutcome.Succeeded);
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that VACUUM preserves staged row order and that later stages continue after the existing sequence.
    /// </summary>
    /// <returns>A task that completes after a post-vacuum stage is read in commit order.</returns>
    [Fact]
    public async Task Vacuum_ShouldPreserveStagedOrderAndContinueTheSequence()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                const string segment = "vacuum-orders";
                string[] markers = ["staged-1", "staged-2", "staged-3"];

                foreach (var marker in markers)
                {
                    await store.StageOutOfBandAsync(segment, CreateDocument(marker), CancellationToken.None).ConfigureAwait(false);
                }

                var before = await CollectAsync(store.ListUnlinkedAsync(segment, null, CancellationToken.None)).ConfigureAwait(false);
                var ordersBefore = await ReadStagedOrdersAsync(database, options.TableName).ConfigureAwait(false);
                await database.ExecuteNonQueryAsync("VACUUM;").ConfigureAwait(false);
                var afterVacuum = await CollectAsync(store.ListUnlinkedAsync(segment, null, CancellationToken.None)).ConfigureAwait(false);
                var ordersAfterVacuum = await ReadStagedOrdersAsync(database, options.TableName).ConfigureAwait(false);

                before.Select(document => document.Action).Should().Equal(markers);
                afterVacuum.Select(document => document.Action).Should().Equal(markers);
                ordersAfterVacuum.Should().Equal(ordersBefore);

                await store.StageOutOfBandAsync(segment, CreateDocument("staged-4"), CancellationToken.None).ConfigureAwait(false);
                var afterAppend = await CollectAsync(store.ListUnlinkedAsync(segment, null, CancellationToken.None)).ConfigureAwait(false);
                var ordersAfterAppend = await ReadStagedOrdersAsync(database, options.TableName).ConfigureAwait(false);

                afterAppend.Select(document => document.Action).Should().Equal(["staged-1", "staged-2", "staged-3", "staged-4"]);
                ordersAfterAppend.Should().HaveCount(4);
                ordersAfterAppend[^1].Should().BeGreaterThan(ordersAfterAppend[^2]);
            }
        }
    }

    /// <summary>
    ///     Verifies that independent WAL writers racing the first audit append leave exactly one head writer.
    /// </summary>
    /// <returns>A task that completes after one append wins and every losing writer reports a head conflict.</returns>
    [Fact]
    public async Task AppendAsync_WhenIndependentWalWritersRace_ShouldLeaveOneHeadWriter()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var options = new SqliteAuditStoreOptions();
            var pragmas = CreateWalPragmas();
            var factories = new SqliteConnectionFactory[4];
            var stores = new SqliteAuditChainStore<SqliteAuditRecord>[4];
            const string segment = "wal-first-append";

            try
            {
                for (var index = 0; index < factories.Length; index++)
                {
                    factories[index] = database.CreateFactory(pragmas);
                    stores[index] = CreateStore(factories[index], options);
                }

                await SqliteAuditSchema.EnsureAsync(factories[0], options).ConfigureAwait(false);
                (await database.ExecuteScalarAsync("PRAGMA journal_mode;").ConfigureAwait(false)).Should().Be("wal");
                var info = new AuditSegmentInfo(
                    segment,
                    "tenant-a",
                    new Dictionary<string, string>(StringComparer.Ordinal),
                    BaseTime);
                var expected = new AuditSegmentHead(info, 0, null, 0, null, null, false, 0);
                var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var attempts = stores.Select((store, index) => Task.Run(
                    async () =>
                    {
                        await start.Task.ConfigureAwait(false);
                        var marker = "racer-" + index;
                        var document = CreateDocument(marker, "tenant-a");
                        document.Segment = segment;
                        document.Sequence = 1;
                        document.Hash = "hash-" + marker;
                        document.HashScheme = AuditHashChainOptions.DefaultSchemeName;
                        var updated = new AuditSegmentHead(info, 1, document.Hash, 1, null, null, false, 1);
                        return await TryAppendAsync(store, segment, expected, document, updated).ConfigureAwait(false);
                    })).ToArray();

                start.SetResult();
                var outcomes = await Task.WhenAll(attempts).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);

                outcomes.Count(outcome => outcome).Should().Be(1);
                outcomes.Count(outcome => !outcome).Should().Be(3);
                var head = await stores[0].ReadHeadAsync(segment, CancellationToken.None).ConfigureAwait(false);
                head.Should().NotBeNull();
                head!.Version.Should().Be(1);
                head.Count.Should().Be(1);
                head.LastSequence.Should().Be(1);
                var documents = await CollectAsync(
                        stores[0].ReadSegmentAsync(segment, 1, null, CancellationToken.None))
                    .ConfigureAwait(false);
                documents.Should().ContainSingle();
                documents[0].Action.Should().Be("racer-" + Array.FindIndex(outcomes, outcome => outcome));
            }
            finally
            {
                foreach (var factory in factories)
                {
                    if (factory is not null)
                    {
                        await factory.DisposeAsync().ConfigureAwait(false);
                    }
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that failed and denied audit records commit on an independent connection before business rollback.
    /// </summary>
    /// <param name="outcome">The non-success outcome to record.</param>
    /// <returns>A task that completes after the audit row survives and the business row is gone.</returns>
    [Theory]
    [InlineData(AuditOutcome.Failed)]
    [InlineData(AuditOutcome.Denied)]
    public async Task WriteAsync_WhenOutcomeIsNonSuccess_ShouldSurviveAmbientRollback(AuditOutcome outcome)
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                await database.ExecuteNonQueryAsync("CREATE TABLE business_rows (id INTEGER PRIMARY KEY);").ConfigureAwait(false);
                var unitOfWork = new SqliteUnitOfWork(factory);
                await using (unitOfWork.ConfigureAwait(false))
                {
                    var services = new ServiceCollection()
                        .AddSingleton<ISqliteTransactionProvider>(unitOfWork)
                        .BuildServiceProvider();
                    await using (services.ConfigureAwait(false))
                    {
                        var store = CreateStore(factory, options);
                        var trail = new SqliteAuditTrail<SqliteAuditRecord>(
                            store,
                            new SqliteAuditRecordMapper(),
                            new SqliteAuditRecordSegmenter(),
                            services);
                        var record = CreateRecord("non-success-" + outcome, outcome, "tenant-a");

                        await unitOfWork.BeginAsync().ConfigureAwait(false);
                        unitOfWork.TryGetCurrent(out var connection, out var transaction).Should().BeTrue();
                        using (var command = connection!.CreateCommand())
                        {
                            command.Transaction = transaction;
                            command.CommandText = "INSERT INTO business_rows (id) VALUES (1);";
                            await command.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
                        }

                        await trail.WriteAsync(record).ConfigureAwait(false);

                        unitOfWork.TryGetCurrent(out _, out _).Should().BeFalse();
                        (await CountAsync(database, "SELECT COUNT(*) FROM business_rows;").ConfigureAwait(false)).Should().Be(0);
                        var stored = await FindUnlinkedAsync(store, record).ConfigureAwait(false);
                        stored.Should().NotBeNull();
                        stored!.Outcome.Should().Be(outcome);
                        stored.Id.Should().Be(record.Id);
                    }
                }
            }
        }
    }

    /// <summary>
    ///     Verifies json_each attribute matching and erasure of linked and staged records carrying tenant PII.
    /// </summary>
    /// <returns>A task that completes after only the non-matching segment retains its document.</returns>
    [Fact]
    public async Task EraseAsync_WithJsonEachAttributes_ShouldRemoveMatchingPiiAndPreserveOtherSegments()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                var attributes = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["class"] = "tax",
                    ["scope.key"] = "customer-a",
                    ["quote\"key"] = "x' OR 1=1 --"
                };

                await AppendRecordAsync(store, "tax", "customer-a", attributes, "pii-tax").ConfigureAwait(false);
                var checkpoint = new AuditCheckpoint(
                    Guid.NewGuid(),
                    "tax",
                    1,
                    1,
                    "hash-pii-tax",
                    AuditHashChainOptions.DefaultSchemeName,
                    AuditCheckpointKind.Regular,
                    BaseTime)
                {
                    Label = "pii-checkpoint",
                    LastPublishError = "pii-checkpoint-error",
                    Signatures = [new AuditCheckpointSignature("hmac-sha256", "pii-signature")]
                };
                await store.StoreCheckpointAsync(checkpoint, CancellationToken.None).ConfigureAwait(false);
                await AppendRecordAsync(
                        store,
                        "operations",
                        "customer-b",
                        new Dictionary<string, string>(StringComparer.Ordinal) { ["class"] = "operations" },
                        "pii-operations")
                    .ConfigureAwait(false);
                await store.StageOutOfBandAsync("staged-pii", CreateDocument("pii-staged", "customer-a"), CancellationToken.None)
                    .ConfigureAwait(false);

                var matching = await CollectAsync(
                        store.ListHeadsAsync(new AuditSegmentFilter(Attributes: attributes), CancellationToken.None))
                    .ConfigureAwait(false);
                matching.Select(head => head.Info.Key).Should().Equal(["tax"]);

                await store.EraseAsync(
                        new AuditSegmentFilter(TenantId: "customer-a", Attributes: attributes),
                        CancellationToken.None)
                    .ConfigureAwait(false);

                (await store.ReadHeadAsync("tax", CancellationToken.None).ConfigureAwait(false)).Should().BeNull();
                (await store.ReadHeadAsync("operations", CancellationToken.None).ConfigureAwait(false)).Should().NotBeNull();
                (await store.ReadCheckpointAsync(checkpoint.Id, CancellationToken.None).ConfigureAwait(false)).Should().BeNull();
                (await CountAsync(
                        database,
                        $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.TableName)} WHERE document LIKE '%pii-tax%' OR document LIKE '%pii-staged%';")
                    .ConfigureAwait(false)).Should().Be(0);
                (await CountAsync(
                        database,
                        $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.CheckpointsTableName)} WHERE label LIKE '%pii-checkpoint%' OR last_publish_error LIKE '%pii-checkpoint%' OR signatures LIKE '%pii-signature%';")
                    .ConfigureAwait(false)).Should().Be(0);
                (await CountAsync(
                        database,
                        $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.TableName)} WHERE document LIKE '%pii-operations%';")
                    .ConfigureAwait(false)).Should().Be(1);
            }
        }
    }

    /// <summary>
    ///     Verifies that optional append-only triggers reject updates and deletes of linked audit records.
    /// </summary>
    /// <returns>A task that completes after both mutation attempts fail and the original row remains.</returns>
    [Fact]
    public async Task AppendOnlyTriggers_ShouldRejectLinkedRecordMutation()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions { EnableAppendOnlyTriggers = true };
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                await SqliteAuditSchema.ValidateAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                await AppendRecordAsync(
                        store,
                        "append-only",
                        "tenant-a",
                        new Dictionary<string, string>(StringComparer.Ordinal),
                        "immutable-record")
                    .ConfigureAwait(false);
                var tableName = SqliteIdentifier.Quote(options.TableName);

                var update = async () => await database
                    .ExecuteNonQueryAsync($"UPDATE {tableName} SET document = '{{\"tampered\":true}}' WHERE sequence > 0;")
                    .ConfigureAwait(false);
                var delete = async () => await database
                    .ExecuteNonQueryAsync($"DELETE FROM {tableName} WHERE sequence > 0;")
                    .ConfigureAwait(false);

                await update.Should().ThrowAsync<SqliteException>().WithMessage("*append-only*").ConfigureAwait(false);
                await delete.Should().ThrowAsync<SqliteException>().WithMessage("*append-only*").ConfigureAwait(false);
                (await CountAsync(database, $"SELECT COUNT(*) FROM {tableName} WHERE sequence > 0;").ConfigureAwait(false)).Should().Be(1);
                (await CountAsync(database, $"SELECT COUNT(*) FROM {tableName} WHERE document LIKE '%immutable-record%';")
                    .ConfigureAwait(false)).Should().Be(1);
            }
        }
    }

    /// <summary>
    ///     Builds the auditing composition with an application-owned SQLite factory.
    /// </summary>
    /// <param name="factory">The connection factory shared with the test.</param>
    /// <param name="options">The audit table options.</param>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildProvider(SqliteConnectionFactory factory, SqliteAuditStoreOptions options)
    {
        var services = new ServiceCollection();
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });
            registry.AddAuditing(auditing =>
            {
                auditing.ForCommands();
                auditing.UseSqliteStore(sqlite =>
                {
                    sqlite.UseConnectionFactory(factory);
                    sqlite.UseOptions(options);
                    sqlite.DisableSchemaInitialization();
                });
            });
        });

        return services.BuildServiceProvider();
    }

    /// <summary>
    ///     Creates a closed SQLite chain store for direct contract-style operations.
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
    ///     Attempts one conditional append and reports a lost WAL race as <see langword="false" />.
    /// </summary>
    /// <param name="store">The store used by one worker.</param>
    /// <param name="segment">The segment every worker targets.</param>
    /// <param name="expected">The empty head version observed before the race.</param>
    /// <param name="document">The worker's linked document.</param>
    /// <param name="updated">The head the worker would create after winning.</param>
    /// <returns><see langword="true" /> when the append wins; otherwise, <see langword="false" />.</returns>
    private static async Task<bool> TryAppendAsync(
        SqliteAuditChainStore<SqliteAuditRecord> store,
        string segment,
        AuditSegmentHead expected,
        SqliteAuditRecord document,
        AuditSegmentHead updated)
    {
        try
        {
            await store.AppendAsync(segment, expected, [document], updated, CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        catch (AuditHeadConflictException)
        {
            return false;
        }
    }

    /// <summary>
    ///     Creates retry settings that leave SQLite WAL locking to arbitrate independent audit writers.
    /// </summary>
    /// <returns>The pragma settings used by worker factories.</returns>
    private static SqlitePragmaOptions CreateWalPragmas()
    {
        return new SqlitePragmaOptions
        {
            JournalMode = SqliteJournalMode.Wal,
            EnableInProcessWriteGate = false,
            BusyTimeoutMs = 10_000,
            MaxRetryAttempts = 20,
            InitialRetryDelay = TimeSpan.FromMilliseconds(5),
            MaxRetryDelay = TimeSpan.FromMilliseconds(100)
        };
    }

    /// <summary>
    ///     Creates one audit record with actor and target data that erasure must remove.
    /// </summary>
    /// <param name="action">The action marker.</param>
    /// <param name="outcome">The mediation outcome.</param>
    /// <param name="tenantId">The tenant identifier.</param>
    /// <returns>The audit record to write.</returns>
    private static AuditRecord CreateRecord(string action, AuditOutcome outcome, string tenantId)
    {
        return new AuditRecord
        {
            Id = Guid.NewGuid(),
            Action = action,
            Actor = new AuditActor
            {
                Id = "actor-" + action,
                Kind = AuditActor.UserKind,
                DisplayName = "display-" + action
            },
            Outcome = outcome,
            OccurredAt = BaseTime,
            Category = "orders",
            TargetKind = "order",
            TargetId = "target-" + action,
            TenantId = tenantId,
            Properties = new Dictionary<string, string>(StringComparer.Ordinal) { ["pii"] = "property-" + action }
        };
    }

    /// <summary>
    ///     Creates one unlinked SQLite audit document carrying a marker and optional tenant.
    /// </summary>
    /// <param name="marker">The marker stored in the action and PII fields.</param>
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
            TenantId = tenantId,
            Properties = new Dictionary<string, string>(StringComparer.Ordinal) { ["pii"] = "property-" + marker }
        };
    }

    /// <summary>
    ///     Appends one linked document and creates its segment head.
    /// </summary>
    /// <param name="store">The chain store.</param>
    /// <param name="segment">The segment key.</param>
    /// <param name="tenantId">The segment tenant.</param>
    /// <param name="attributes">The segment attributes.</param>
    /// <param name="marker">The document marker.</param>
    /// <returns>A task that completes after the append commits.</returns>
    private static async Task AppendRecordAsync(
        IAuditChainStore<SqliteAuditRecord> store,
        string segment,
        string tenantId,
        IReadOnlyDictionary<string, string> attributes,
        string marker)
    {
        var info = new AuditSegmentInfo(segment, tenantId, attributes, BaseTime);
        var expected = new AuditSegmentHead(info, 0, null, 0, null, null, false, 0);
        var document = CreateDocument(marker, tenantId);
        document.Segment = segment;
        document.Sequence = 1;
        document.Hash = "hash-" + marker;
        document.HashScheme = AuditHashChainOptions.DefaultSchemeName;
        var updated = new AuditSegmentHead(info, 1, document.Hash, 1, null, null, false, 1);

        await store.AppendAsync(segment, expected, [document], updated, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    ///     Finds one unlinked document by its record identity.
    /// </summary>
    /// <param name="store">The chain store.</param>
    /// <param name="record">The record whose mapped document should be found.</param>
    /// <returns>The stored document, or <see langword="null" /> when it is absent.</returns>
    private static async Task<SqliteAuditRecord?> FindUnlinkedAsync(
        IAuditChainStore<SqliteAuditRecord> store,
        AuditRecord record)
    {
        var segment = new SqliteAuditRecordSegmenter().SegmentOf(new SqliteAuditRecord
        {
            Category = record.Category,
            TenantId = record.TenantId,
            OccurredAt = record.OccurredAt
        });
        var documents = await CollectAsync(store.ListUnlinkedAsync(segment, null, CancellationToken.None)).ConfigureAwait(false);
        return documents.SingleOrDefault(document => document.Id == record.Id);
    }

    /// <summary>
    ///     Reads staged_order values in persisted order through an independent connection.
    /// </summary>
    /// <param name="database">The temporary database.</param>
    /// <param name="tableName">The audit records table.</param>
    /// <returns>The staged order values.</returns>
    private static async Task<long[]> ReadStagedOrdersAsync(SqliteTestDatabase database, string tableName)
    {
        using var connection = await database.OpenConnectionAsync().ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT staged_order FROM {SqliteIdentifier.Quote(tableName)} ORDER BY staged_order ASC;";
        using var reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
        List<long> orders = [];

        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            orders.Add(reader.GetInt64(0));
        }

        return [.. orders];
    }

    /// <summary>
    ///     Drains an asynchronous stream into a list while preserving enumeration order.
    /// </summary>
    /// <typeparam name="T">The streamed item type.</typeparam>
    /// <param name="source">The stream to drain.</param>
    /// <returns>The streamed items in enumeration order.</returns>
    private static async Task<IReadOnlyList<T>> CollectAsync<T>(IAsyncEnumerable<T> source)
    {
        List<T> items = [];
        var enumerator = source.GetAsyncEnumerator(CancellationToken.None);

        try
        {
            while (await enumerator.MoveNextAsync().ConfigureAwait(false))
            {
                items.Add(enumerator.Current);
            }
        }
        finally
        {
            await enumerator.DisposeAsync().ConfigureAwait(false);
        }

        return items;
    }

    /// <summary>
    ///     Counts rows selected by a statement through an independent connection.
    /// </summary>
    /// <param name="database">The temporary database.</param>
    /// <param name="sql">A statement returning one integer count.</param>
    /// <returns>The selected count.</returns>
    private static async Task<long> CountAsync(SqliteTestDatabase database, string sql)
    {
        var result = await database.ExecuteScalarAsync(sql).ConfigureAwait(false);
        return Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture);
    }
}
