using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Storage.Sqlite;

namespace LiteBus.ConsumerSmoke;

/// <summary>
///     Drives the native SQLite outbox store with an explicit <see cref="TimeProvider" />: lease visibility and
///     lease stamps follow the supplied clock, so a caller timestamp far ahead of that clock leases nothing until
///     the clock passes the row visibility time.
/// </summary>
internal static class SqliteOutboxTimeProviderSmoke
{
    /// <summary>
    ///     The fixed instant the explicit clock reports at the start of the scenario.
    /// </summary>
    private static readonly DateTimeOffset BaseTime = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    ///     Runs the explicit TimeProvider scenario on a temporary database file, with no database server.
    /// </summary>
    /// <returns>A task that completes when the scenario has passed.</returns>
    internal static async Task RunAsync()
    {
        await using var database = new TempSqliteDatabase();
        await SqliteOutboxSchema.EnsureAsync(database.Factory).ConfigureAwait(false);

        var clock = new MutableTimeProvider(BaseTime);
        var store = new SqliteOutboxStore(database.Factory, timeProvider: clock);
        var messageId = Guid.NewGuid();
        var envelope = new OutboxEnvelope
        {
            Id = messageId,
            ContractName = "smoke.sqlite.events.timed",
            ContractVersion = 1,
            Payload = "{\"note\":\"explicit-clock\"}",
            CreatedAt = BaseTime,
            VisibleAfter = BaseTime.AddMinutes(10),
            Status = OutboxStatus.Pending,
            AttemptCount = 0,
            IdempotencyKey = $"smoke-sqlite-timeprovider:{messageId:N}"
        };

        var enqueued = await store.EnqueueAsync(envelope).ConfigureAwait(false);
        Smoke.Expect(enqueued.Outcome == OutboxEnqueueOutcome.Enqueued, "the timed SQLite enqueue is stored");

        var early = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "smoke-sqlite-timed-publisher-1",
            Now = BaseTime.AddDays(1),
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);
        Smoke.Expect(early.Count == 0, "the explicit clock leases nothing before the visibility time");

        clock.UtcNowValue = BaseTime.AddMinutes(11);
        var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "smoke-sqlite-timed-publisher-1",
            Now = BaseTime,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        Smoke.Expect(leased.Count == 1, "the explicit clock leases the row after the visibility time");
        Smoke.Expect(leased[0].Id == messageId, "the explicit clock leases the timed row");
        Smoke.Expect(
            leased[0].LastAttemptedAt == clock.UtcNowValue,
            "the lease attempt stamp comes from the explicit clock");
        Smoke.Expect(
            leased[0].LeaseExpiresAt == clock.UtcNowValue.AddMinutes(5),
            "the lease expiry comes from the explicit clock");
    }

    /// <summary>
    ///     A <see cref="TimeProvider" /> whose current instant the scenario sets directly.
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
