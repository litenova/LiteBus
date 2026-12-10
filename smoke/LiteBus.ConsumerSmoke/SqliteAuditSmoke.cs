using LiteBus.Auditing;
using LiteBus.Auditing.Abstractions;
using LiteBus.Auditing.Storage.Sqlite;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.ConsumerSmoke;

/// <summary>
///     Writes one audit record through the native SQLite audit trail on a temporary database file and reads the
///     staged document back through the SQLite chain store, with no database server.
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
                auditing.UseSqliteStore(sqlite =>
                {
                    sqlite.UseConnectionFactory(database.Factory);
                    sqlite.UseOptions(options);
                    sqlite.DisableSchemaInitialization();
                });
            });
        });

        await using var provider = services.BuildServiceProvider();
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
    }
}
