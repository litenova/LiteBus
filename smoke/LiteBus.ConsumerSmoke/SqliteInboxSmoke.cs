using LiteBus.Inbox.Abstractions;
using LiteBus.Inbox.Storage.Sqlite;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.Processing;

namespace LiteBus.ConsumerSmoke;

/// <summary>
///     Drives the native SQLite inbox store through acceptance, leasing, retry, completion, and retention on a
///     temporary database file, with no database server.
/// </summary>
internal static class SqliteInboxSmoke
{
    /// <summary>
    ///     Runs the SQLite inbox scenario.
    /// </summary>
    /// <returns>A task that completes when the scenario has passed.</returns>
    internal static async Task RunAsync()
    {
        await using var database = new TempSqliteDatabase();
        await SqliteInboxSchema.EnsureAsync(database.Factory).ConfigureAwait(false);

        var store = new SqliteInboxStore(database.Factory);
        var commandId = Guid.NewGuid();
        var envelope = new InboxEnvelope
        {
            Id = commandId,
            ContractName = "smoke.sqlite.commands.ship",
            ContractVersion = 1,
            Payload = "{\"orderId\":\"1\"}",
            CreatedAt = DateTimeOffset.UtcNow,
            AttemptCount = 0,
            Status = InboxStatus.Pending,
            IdempotencyKey = $"ship-sqlite:{commandId:N}"
        };

        var first = await store.EnqueueAsync(envelope).ConfigureAwait(false);
        Smoke.Expect(first.Outcome == InboxAcceptOutcome.Accepted, "the first SQLite accept is stored");

        var duplicate = await store.EnqueueAsync(envelope with { Id = Guid.NewGuid() }).ConfigureAwait(false);
        Smoke.Expect(duplicate.Outcome == InboxAcceptOutcome.AlreadyAccepted, "a duplicate SQLite key reports AlreadyAccepted");

        var leased = await LeaseAsync(store, "smoke-sqlite-worker-1").ConfigureAwait(false);
        var renewed = await store.RenewLeaseAsync(new LeaseRenewalRequest(
            commandId,
            "smoke-sqlite-worker-1",
            leased.LeaseGeneration,
            TimeSpan.FromMinutes(1),
            DateTimeOffset.UtcNow.AddMinutes(1))).ConfigureAwait(false);
        Smoke.Expect(renewed, "the SQLite lease owner renews its lease");

        await store.PersistAsync([leased.AsFailed(MessageFailure.FromError("handler failed", DateTimeOffset.UtcNow))]).ConfigureAwait(false);
        var retried = await LeaseAsync(store, "smoke-sqlite-worker-2").ConfigureAwait(false);
        await store.PersistAsync([retried.AsCompleted()]).ConfigureAwait(false);

        var page = await store.QueryAsync(
            new InboxMessageFilter { MessageIds = [commandId] },
            new InboxMessagePageRequest { PageSize = 10 }).ConfigureAwait(false);
        Smoke.Expect(page.Items.Count == 1 && page.Items[0].Status == InboxStatus.Completed, "the SQLite command ends completed");

        var deleted = await store.DeleteCompletedOlderThanAsync(DateTimeOffset.UtcNow.AddMinutes(1)).ConfigureAwait(false);
        Smoke.Expect(deleted == 1, "SQLite retention deletes the completed command");
    }

    /// <summary>
    ///     Leases the single pending SQLite command.
    /// </summary>
    /// <param name="store">The SQLite inbox store.</param>
    /// <param name="owner">The lease owner.</param>
    /// <returns>The leased envelope.</returns>
    private static async Task<InboxEnvelope> LeaseAsync(SqliteInboxStore store, string owner)
    {
        var leased = await store.LeasePendingAsync(new InboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = owner,
            Now = DateTimeOffset.UtcNow.AddSeconds(5),
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        Smoke.Expect(leased.Count == 1, $"{owner} leases exactly one SQLite command");
        return leased[0];
    }
}
