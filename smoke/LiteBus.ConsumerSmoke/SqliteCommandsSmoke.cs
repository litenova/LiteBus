using LiteBus.Commands.Storage.Sqlite;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.ConsumerSmoke;

/// <summary>
///     Drives the native SQLite idempotency store through claim, completion, replay, and release on a temporary
///     database file, with no database server.
/// </summary>
internal static class SqliteCommandsSmoke
{
    /// <summary>
    ///     Runs the SQLite idempotency scenario.
    /// </summary>
    /// <returns>A task that completes when the scenario has passed.</returns>
    internal static async Task RunAsync()
    {
        await using var database = new TempSqliteDatabase();
        await SqliteIdempotencySchema.EnsureAsync(database.Factory).ConfigureAwait(false);

        var store = new SqliteIdempotencyStore(database.Factory);
        var key = $"smoke-sqlite:{Guid.NewGuid():N}";

        var claim = await store.TryClaimAsync(key, "fp-1").ConfigureAwait(false);
        Smoke.Expect(claim.Outcome == IdempotencyClaimOutcome.Granted, "a new SQLite key is granted");

        await store.CompleteAsync(key, claim.ClaimToken!, "{\"receipt\":\"r-1\"}").ConfigureAwait(false);

        var replay = await store.TryClaimAsync(key, "fp-1").ConfigureAwait(false);
        Smoke.Expect(replay.Outcome == IdempotencyClaimOutcome.AlreadyCompleted, "a completed SQLite key replays");
        Smoke.Expect(replay.Payload == "{\"receipt\":\"r-1\"}", "the SQLite replay returns the stored payload");
        Smoke.Expect(
            store is ISeparatelyCommittedIdempotencyStore,
            "the SQLite store settles separately from the unit of work");

        var failedKey = $"smoke-sqlite:{Guid.NewGuid():N}";

        var firstAttempt = await store.TryClaimAsync(failedKey, "fp-1").ConfigureAwait(false);
        Smoke.Expect(firstAttempt.Outcome == IdempotencyClaimOutcome.Granted, "a new SQLite key is granted before the commit");

        await store.ReleaseAsync(failedKey, firstAttempt.ClaimToken!).ConfigureAwait(false);

        var retry = await store.TryClaimAsync(failedKey, "fp-1").ConfigureAwait(false);
        Smoke.Expect(retry.Outcome == IdempotencyClaimOutcome.Granted, "a SQLite retry after a failed commit runs again");

        await store.CompleteAsync(failedKey, retry.ClaimToken!, "{\"receipt\":\"r-2\"}").ConfigureAwait(false);

        var finalReplay = await store.TryClaimAsync(failedKey, "fp-1").ConfigureAwait(false);
        Smoke.Expect(finalReplay.Outcome == IdempotencyClaimOutcome.AlreadyCompleted, "the retried SQLite key replays once completed");
        Smoke.Expect(finalReplay.Payload == "{\"receipt\":\"r-2\"}", "the retried SQLite replay returns the stored payload");
    }
}
