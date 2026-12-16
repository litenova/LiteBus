using LiteBus.Auditing;
using LiteBus.Auditing.Abstractions;
using LiteBus.Auditing.Storage.Sqlite;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.ConsumerSmoke;

/// <summary>
///     Writes one audit record through the native SQLite audit trail on a temporary database file, reads the staged
///     document back through the SQLite chain store, links it through <see cref="IAuditLinker" /> with no background
///     service, and erases its segment through <see cref="IAuditChain" /> inside an ambient SQLite transaction,
///     with no database server.
/// </summary>
internal static class SqliteAuditSmoke
{
    /// <summary>
    ///     Runs the SQLite audit scenario.
    /// </summary>
    /// <returns>A task that completes when the scenario has passed.</returns>
    internal static async Task RunAsync()
    {
        await using var database = new TempSqliteDatabase();
        var options = new SqliteAuditStoreOptions();
        await SqliteAuditSchema.EnsureAsync(database.Factory, options).ConfigureAwait(false);

        var services = new ServiceCollection();
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });
            registry.AddAuditing(auditing =>
            {
                auditing.ForCommands();
                auditing.UseHashChain(_ =>
                {
                });
                auditing.UseSqliteStore(sqlite =>
                {
                    sqlite.UseConnectionFactory(database.Factory);
                    sqlite.UseOptions(options);
                    sqlite.DisableSchemaInitialization();
                });
            });
        });

        await using var provider = services.BuildServiceProvider(Smoke.DevelopmentValidation);
        using var scope = provider.CreateScope();
        var trail = scope.ServiceProvider.GetRequiredService<IAuditTrail>();
        var record = new AuditRecord
        {
            Id = Guid.NewGuid(),
            Action = "smoke-sqlite-audit",
            Actor = new AuditActor
            {
                Id = "actor-smoke-sqlite-audit",
                Kind = AuditActor.UserKind,
                DisplayName = "display-smoke-sqlite-audit"
            },
            Outcome = AuditOutcome.Succeeded,
            OccurredAt = DateTimeOffset.UtcNow,
            Category = "smoke-sqlite",
            TargetKind = "order",
            TargetId = "target-smoke-sqlite-audit",
            TenantId = "tenant-a",
            Properties = new Dictionary<string, string>(StringComparer.Ordinal) { ["pii"] = "property-smoke-sqlite-audit" }
        };

        await trail.WriteAsync(record).ConfigureAwait(false);

        var store = scope.ServiceProvider.GetRequiredService<IAuditChainStore<SqliteAuditRecord>>();
        var segment = new SqliteAuditRecordSegmenter().SegmentOf(new SqliteAuditRecord
        {
            Category = record.Category,
            TenantId = record.TenantId,
            OccurredAt = record.OccurredAt
        });
        SqliteAuditRecord? stored = null;
        await foreach (var document in store.ListUnlinkedAsync(segment, null, CancellationToken.None).ConfigureAwait(false))
        {
            if (document.Id == record.Id)
            {
                stored = document;
            }
        }

        Smoke.Expect(stored is not null, "the SQLite audit record is staged");
        Smoke.Expect(stored!.Action == record.Action, "the SQLite audit action round-trips");
        Smoke.Expect(stored.Outcome == AuditOutcome.Succeeded, "the SQLite audit outcome round-trips");

        var linker = scope.ServiceProvider.GetRequiredService<IAuditLinker>();
        var linkedCount = await linker.SweepAsync(TimeSpan.Zero).ConfigureAwait(false);
        Smoke.Expect(
            linkedCount >= 1,
            "the audit linker sweeps the staged SQLite record with no background service running");

        SqliteAuditRecord? linkedRecord = null;
        await foreach (var document in store.ReadSegmentAsync(segment, 1, null, CancellationToken.None).ConfigureAwait(false))
        {
            if (document.Id == record.Id)
            {
                linkedRecord = document;
            }
        }

        Smoke.Expect(linkedRecord is not null, "the SQLite audit record is linked in its segment");
        Smoke.Expect(linkedRecord!.Sequence >= 1, "the linked SQLite audit record carries a segment sequence");

        var stillUnlinked = 0;
        await foreach (var document in store.ListUnlinkedAsync(segment, null, CancellationToken.None).ConfigureAwait(false))
        {
            if (document.Id == record.Id)
            {
                stillUnlinked++;
            }
        }

        Smoke.Expect(stillUnlinked == 0, "the swept SQLite audit record is no longer unlinked");

        var chain = scope.ServiceProvider.GetRequiredService<IAuditChain>();
        var unitOfWork = new SqliteUnitOfWork(database.Factory);
        await using (unitOfWork.ConfigureAwait(false))
        {
            await unitOfWork.BeginAsync().ConfigureAwait(false);

            var erased = await chain.EraseAsync(
                    new AuditSegmentFilter(TenantId: record.TenantId),
                    "smoke SQLite audit erasure")
                .WaitAsync(TimeSpan.FromSeconds(30))
                .ConfigureAwait(false);
            Smoke.Expect(erased >= 1, "erasure inside an ambient SQLite transaction erases the segment");

            await unitOfWork.CommitAsync().ConfigureAwait(false);
        }

        var headAfterErasure = await store.ReadHeadAsync(segment, CancellationToken.None).ConfigureAwait(false);
        Smoke.Expect(headAfterErasure is null, "the erased SQLite audit segment has no head after commit");
    }
}
