using LiteBus.Auditing.Abstractions;
using LiteBus.Auditing.Storage.Sqlite;
using LiteBus.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.UnitTests.Sqlite.Auditing;

/// <summary>
///     Verifies that an intent audit record written while an ambient SQLite transaction is active completes
///     without deadlocking on the ambient write lock and survives the ambient transaction outcome.
/// </summary>
public sealed class SqliteAuditTrailIntentAmbientTests
{
    /// <summary>
    ///     Gets the UTC-second baseline used for deterministic audit timestamps.
    /// </summary>
    private static readonly DateTimeOffset BaseTime = DateTimeOffset.FromUnixTimeSeconds(
        DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    /// <summary>
    ///     Verifies that an intent record written after its own unit of work began is staged when that unit of
    ///     work commits.
    /// </summary>
    /// <returns>A task that completes when the intent record is found after commit.</returns>
    [Fact]
    public async Task WriteIntent_WhenOwnUnitOfWorkIsActive_ShouldStageAfterCommit()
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
                var record = CreateRecord("intent-own-commit", AuditOutcome.Intent, "tenant-a");

                var unitOfWork = new SqliteUnitOfWork(factory);
                await using (unitOfWork.ConfigureAwait(false))
                {
                    var services = new ServiceCollection()
                        .AddSingleton<ISqliteTransactionProvider>(unitOfWork)
                        .BuildServiceProvider();
                    await using (services.ConfigureAwait(false))
                    {
                        var trail = new SqliteAuditTrail<SqliteAuditRecord>(
                            store,
                            new SqliteAuditRecordMapper(),
                            new SqliteAuditRecordSegmenter(),
                            services);

                        await unitOfWork.BeginAsync().ConfigureAwait(false);
                        await trail.WriteAsync(record)
                            .WaitAsync(TimeSpan.FromSeconds(5))
                            .ConfigureAwait(false);
                        await unitOfWork.CommitAsync().ConfigureAwait(false);
                    }
                }

                var stored = await FindUnlinkedAsync(store, record).ConfigureAwait(false);
                stored.Should().NotBeNull();
                stored!.Outcome.Should().Be(AuditOutcome.Intent);
            }
        }
    }

    /// <summary>
    ///     Verifies that an intent record written after its own unit of work began still stages when that unit
    ///     of work rolls back, because the intent never joins the business transaction.
    /// </summary>
    /// <returns>A task that completes when the intent record is found after rollback.</returns>
    [Fact]
    public async Task WriteIntent_WhenOwnUnitOfWorkRollsBack_ShouldStillStageTheIntentRecord()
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
                var record = CreateRecord("intent-own-rollback", AuditOutcome.Intent, "tenant-a");

                var unitOfWork = new SqliteUnitOfWork(factory);
                await using (unitOfWork.ConfigureAwait(false))
                {
                    var services = new ServiceCollection()
                        .AddSingleton<ISqliteTransactionProvider>(unitOfWork)
                        .BuildServiceProvider();
                    await using (services.ConfigureAwait(false))
                    {
                        var trail = new SqliteAuditTrail<SqliteAuditRecord>(
                            store,
                            new SqliteAuditRecordMapper(),
                            new SqliteAuditRecordSegmenter(),
                            services);

                        await unitOfWork.BeginAsync().ConfigureAwait(false);
                        await trail.WriteAsync(record)
                            .WaitAsync(TimeSpan.FromSeconds(5))
                            .ConfigureAwait(false);
                        await unitOfWork.RollbackAsync().ConfigureAwait(false);
                    }
                }

                var stored = await FindUnlinkedAsync(store, record).ConfigureAwait(false);
                stored.Should().NotBeNull();
                stored!.Outcome.Should().Be(AuditOutcome.Intent);
            }
        }
    }

    /// <summary>
    ///     Verifies that an intent record written without a provider transaction inside an outer ambient
    ///     transaction stages after the outer transaction completes, surviving its rollback.
    /// </summary>
    /// <returns>A task that completes when the intent record is found after the outer rollback.</returns>
    [Fact]
    public async Task WriteIntent_WhenOuterAmbientTransactionIsActive_ShouldStageAfterOuterRollback()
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
                var record = CreateRecord("intent-outer-rollback", AuditOutcome.Intent, "tenant-a");
                var trail = new SqliteAuditTrail<SqliteAuditRecord>(
                    store,
                    new SqliteAuditRecordMapper(),
                    new SqliteAuditRecordSegmenter());

                var unitOfWork = new SqliteUnitOfWork(factory);
                await using (unitOfWork.ConfigureAwait(false))
                {
                    await unitOfWork.BeginAsync().ConfigureAwait(false);
                    await trail.WriteAsync(record)
                        .WaitAsync(TimeSpan.FromSeconds(5))
                        .ConfigureAwait(false);
                    await unitOfWork.RollbackAsync().ConfigureAwait(false);
                }

                var stored = await FindUnlinkedAsync(store, record).ConfigureAwait(false);
                stored.Should().NotBeNull();
                stored!.Outcome.Should().Be(AuditOutcome.Intent);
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
    ///     Creates one audit record with actor and target data.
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
            TenantId = tenantId
        };
    }

    /// <summary>
    ///     Finds a staged unlinked audit document matching <paramref name="record" />.
    /// </summary>
    /// <param name="store">The chain store.</param>
    /// <param name="record">The record to find.</param>
    /// <returns>The stored document, or <see langword="null" /> when no staged row matches.</returns>
    private static async Task<SqliteAuditRecord?> FindUnlinkedAsync(
        IAuditChainStore<SqliteAuditRecord> store,
        AuditRecord record)
    {
        var segment = new SqliteAuditRecordSegmenter().SegmentOf(new SqliteAuditRecord
        {
            Category = record.Category,
            OccurredAt = record.OccurredAt,
            TenantId = record.TenantId
        });

        List<SqliteAuditRecord> items = [];
        await foreach (var item in store.ListUnlinkedAsync(segment, null, CancellationToken.None)
                           .ConfigureAwait(false))
        {
            items.Add(item);
        }

        return items.SingleOrDefault(document => document.Id == record.Id);
    }
}
