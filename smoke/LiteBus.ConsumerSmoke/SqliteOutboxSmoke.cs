using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Storage.Sqlite;

namespace LiteBus.ConsumerSmoke;

/// <summary>
///     Drives the native SQLite outbox store through enqueue, leasing, retry, dead-letter, publish, and retention on
///     a temporary database file, with no database server.
/// </summary>
internal static class SqliteOutboxSmoke
{
    /// <summary>
    ///     Runs the SQLite outbox scenario.
    /// </summary>
    /// <returns>A task that completes when the scenario has passed.</returns>
    internal static async Task RunAsync()
    {
        await using var database = new TempSqliteDatabase();
        await SqliteOutboxSchema.EnsureAsync(database.Factory).ConfigureAwait(false);

        var store = new SqliteOutboxStore(database.Factory);
        var messageId = Guid.NewGuid();
        var envelope = new OutboxEnvelope
        {
            Id = messageId,
            ContractName = "smoke.sqlite.events.submitted",
            ContractVersion = 1,
            Payload = "{\"note\":\"Grüße 漢字 😀\"}",
            CreatedAt = DateTimeOffset.UtcNow,
            Status = OutboxStatus.Pending,
            AttemptCount = 0,
            IdempotencyKey = $"smoke-sqlite:{messageId:N}"
        };

        var first = await store.EnqueueAsync(envelope).ConfigureAwait(false);
        Smoke.Expect(first.Outcome == OutboxEnqueueOutcome.Enqueued, "the first SQLite enqueue is stored");

        var duplicate = await store.EnqueueAsync(envelope with { Id = Guid.NewGuid() }).ConfigureAwait(false);
        Smoke.Expect(duplicate.Outcome == OutboxEnqueueOutcome.AlreadyEnqueued, "a duplicate SQLite key reports AlreadyEnqueued");

        var leased = await LeaseAsync(store, "smoke-sqlite-publisher-1").ConfigureAwait(false);
        var renewed = await store.RenewLeaseAsync(new LeaseRenewalRequest(
            messageId,
            "smoke-sqlite-publisher-1",
            leased.LeaseGeneration,
            TimeSpan.FromMinutes(1),
            DateTimeOffset.UtcNow.AddMinutes(1))).ConfigureAwait(false);
        Smoke.Expect(renewed, "the SQLite lease owner renews its lease");

        await store.PersistAsync([leased.AsFailed(MessageFailure.FromError("broker down", DateTimeOffset.UtcNow))]).ConfigureAwait(false);
        var retried = await LeaseAsync(store, "smoke-sqlite-publisher-2").ConfigureAwait(false);

        await store.PersistAsync([retried.AsDeadLettered(MessageFailure.FromError("poison", DateTimeOffset.UtcNow))]).ConfigureAwait(false);
        var requeued = await store.RequeueAsync([messageId]).ConfigureAwait(false);
        Smoke.Expect(requeued.Requeued == 1, "a dead-lettered SQLite message requeues");

        var final = await LeaseAsync(store, "smoke-sqlite-publisher-3").ConfigureAwait(false);
        await store.PersistAsync([final.AsPublished(DateTimeOffset.UtcNow)]).ConfigureAwait(false);

        var page = await store.QueryAsync(
            new OutboxMessageFilter { MessageIds = [messageId] },
            new OutboxMessagePageRequest { PageSize = 10 }).ConfigureAwait(false);
        Smoke.Expect(page.Items.Count == 1 && page.Items[0].Status == OutboxStatus.Published, "the SQLite message ends published");
        Smoke.Expect(page.Items[0].Payload == envelope.Payload, "the SQLite payload round-trips unchanged");

        var deleted = await store.DeletePublishedOlderThanAsync(DateTimeOffset.UtcNow.AddMinutes(1)).ConfigureAwait(false);
        Smoke.Expect(deleted == 1, "SQLite retention deletes the published message");
    }

    /// <summary>
    ///     Leases the single pending SQLite message.
    /// </summary>
    /// <param name="store">The SQLite outbox store.</param>
    /// <param name="owner">The lease owner.</param>
    /// <returns>The leased envelope.</returns>
    private static async Task<OutboxEnvelope> LeaseAsync(SqliteOutboxStore store, string owner)
    {
        var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = owner,
            Now = DateTimeOffset.UtcNow.AddSeconds(5),
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        Smoke.Expect(leased.Count == 1, $"{owner} leases exactly one SQLite message");
        return leased[0];
    }
}
