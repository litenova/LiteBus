using LiteBus.Messaging.Abstractions;

namespace LiteBus.Storage.Testing;

/// <summary>
///     Shared contract tests for idempotency store implementations.
/// </summary>
/// <remarks>
///     Derived classes provide stores that share one backing table for each test case and a provider-specific way to
///     age an unsettled claim past the configured timeout. The base tests use only the store-neutral contract.
/// </remarks>
public abstract class IdempotencyStoreContractTests
{
    /// <summary>
    ///     Creates an idempotency store isolated for one test case.
    /// </summary>
    /// <returns>The store under test, starting empty.</returns>
    /// <remarks>
    ///     Repeated calls within one test must address the same backing table so separately created stores coordinate
    ///     concurrent claims.
    /// </remarks>
    protected abstract IIdempotencyStore CreateStore();

    /// <summary>
    ///     Makes an unsettled claim old enough for the store to take it over.
    /// </summary>
    /// <param name="key">The key whose live claim should be aged past the configured timeout.</param>
    /// <param name="cancellationToken">A token that cancels the provider-specific update.</param>
    /// <returns>A task that completes when the claim can be treated as abandoned.</returns>
    /// <remarks>
    ///     The implementation must not complete or release the claim. It exists because the timeout is store
    ///     configuration and is not exposed by <see cref="IIdempotencyStore" />.
    /// </remarks>
    protected abstract Task ExpireClaimAsync(string key, CancellationToken cancellationToken);

    /// <summary>
    ///     Verifies that a new key is granted once and remains in flight while its claim is unsettled.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task TryClaimAsync_WhenKeyIsNew_ShouldGrantOnceAndReportInFlight()
    {
        var store = CreateStore();
        try
        {
            var key = "idem:" + Guid.NewGuid().ToString("N");

            var granted = await store.TryClaimAsync(key, "fingerprint-a", CancellationToken.None).ConfigureAwait(false);
            var inFlight = await store.TryClaimAsync(key, "fingerprint-b", CancellationToken.None).ConfigureAwait(false);

            granted.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
            granted.ClaimToken.Should().NotBeNullOrWhiteSpace();
            inFlight.Outcome.Should().Be(IdempotencyClaimOutcome.InFlight);
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that a completed key replays its stored payload without running again.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task TryClaimAsync_WhenKeyIsCompleted_ShouldReplayStoredPayload()
    {
        var store = CreateStore();
        try
        {
            var key = "idem:" + Guid.NewGuid().ToString("N");
            const string payload = """{"receipt":"r-1"}""";

            var first = await store.TryClaimAsync(key, "fingerprint-a", CancellationToken.None).ConfigureAwait(false);
            first.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
            await store.CompleteAsync(key, first.ClaimToken!, payload, CancellationToken.None).ConfigureAwait(false);

            var replay = await store.TryClaimAsync(key, "fingerprint-a", CancellationToken.None).ConfigureAwait(false);

            replay.Outcome.Should().Be(IdempotencyClaimOutcome.AlreadyCompleted);
            replay.Payload.Should().Be(payload);
            replay.ClaimToken.Should().BeNull();
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that a completed key rejects different content while replaying matching content.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task TryClaimAsync_WhenCompletedFingerprintDiffers_ShouldReportMismatch()
    {
        var store = CreateStore();
        try
        {
            var key = "idem:" + Guid.NewGuid().ToString("N");

            var first = await store.TryClaimAsync(key, "fingerprint-a", CancellationToken.None).ConfigureAwait(false);
            first.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
            await store.CompleteAsync(key, first.ClaimToken!, "payload-a", CancellationToken.None).ConfigureAwait(false);

            var mismatch = await store.TryClaimAsync(key, "fingerprint-b", CancellationToken.None).ConfigureAwait(false);
            var replay = await store.TryClaimAsync(key, "fingerprint-a", CancellationToken.None).ConfigureAwait(false);

            mismatch.Outcome.Should().Be(IdempotencyClaimOutcome.FingerprintMismatch);
            replay.Outcome.Should().Be(IdempotencyClaimOutcome.AlreadyCompleted);
            replay.Payload.Should().Be("payload-a");
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that an abandoned claim can be taken over and late settlement cannot affect the new claimant.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task TryClaimAsync_WhenClaimExpires_ShouldTakeOverAndFenceLateSettlement()
    {
        var store = CreateStore();
        try
        {
            var key = "idem:" + Guid.NewGuid().ToString("N");

            var abandoned = await store.TryClaimAsync(key, "fingerprint-a", CancellationToken.None).ConfigureAwait(false);
            abandoned.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
            await ExpireClaimAsync(key, CancellationToken.None).ConfigureAwait(false);

            var takeover = await store.TryClaimAsync(key, "fingerprint-b", CancellationToken.None).ConfigureAwait(false);
            takeover.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
            takeover.ClaimToken.Should().NotBe(abandoned.ClaimToken);

            await store.CompleteAsync(key, abandoned.ClaimToken!, "stale-payload", CancellationToken.None).ConfigureAwait(false);
            await store.ReleaseAsync(key, abandoned.ClaimToken!, CancellationToken.None).ConfigureAwait(false);

            var stillHeld = await store.TryClaimAsync(key, "fingerprint-b", CancellationToken.None).ConfigureAwait(false);
            stillHeld.Outcome.Should().Be(IdempotencyClaimOutcome.InFlight);

            await store.CompleteAsync(key, takeover.ClaimToken!, "fresh-payload", CancellationToken.None).ConfigureAwait(false);

            var replay = await store.TryClaimAsync(key, "fingerprint-b", CancellationToken.None).ConfigureAwait(false);
            var staleFingerprint = await store.TryClaimAsync(key, "fingerprint-a", CancellationToken.None).ConfigureAwait(false);
            replay.Outcome.Should().Be(IdempotencyClaimOutcome.AlreadyCompleted);
            replay.Payload.Should().Be("fresh-payload");
            staleFingerprint.Outcome.Should().Be(IdempotencyClaimOutcome.FingerprintMismatch);
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that release permits an immediate retry but cannot undo completion.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task ReleaseAsync_ShouldAllowReclaimUntilTheKeyIsCompleted()
    {
        var store = CreateStore();
        try
        {
            var key = "idem:" + Guid.NewGuid().ToString("N");

            var first = await store.TryClaimAsync(key, fingerprint: null, CancellationToken.None).ConfigureAwait(false);
            first.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
            await store.ReleaseAsync(key, first.ClaimToken!, CancellationToken.None).ConfigureAwait(false);

            var retry = await store.TryClaimAsync(key, fingerprint: null, CancellationToken.None).ConfigureAwait(false);
            retry.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
            await store.CompleteAsync(key, retry.ClaimToken!, payload: null, CancellationToken.None).ConfigureAwait(false);
            await store.ReleaseAsync(key, retry.ClaimToken!, CancellationToken.None).ConfigureAwait(false);

            var replay = await store.TryClaimAsync(key, fingerprint: null, CancellationToken.None).ConfigureAwait(false);
            replay.Outcome.Should().Be(IdempotencyClaimOutcome.AlreadyCompleted);
            replay.Payload.Should().BeNull();
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that concurrent claimants cannot both acquire an unstarted key.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task TryClaimAsync_WhenCallersRace_ShouldGrantExactlyOneClaim()
    {
        var firstStore = CreateStore();
        try
        {
            var secondStore = CreateStore();
            try
            {
                var key = "idem:" + Guid.NewGuid().ToString("N");

                var claims = await Task.WhenAll(
                    firstStore.TryClaimAsync(key, fingerprint: null, CancellationToken.None),
                    secondStore.TryClaimAsync(key, fingerprint: null, CancellationToken.None)).ConfigureAwait(false);

                claims.Should().ContainSingle(claim => claim.Outcome == IdempotencyClaimOutcome.Granted);
                claims.Should().ContainSingle(claim => claim.Outcome == IdempotencyClaimOutcome.InFlight);

                var grantedIndex = Array.FindIndex(claims, claim => claim.Outcome == IdempotencyClaimOutcome.Granted);
                var granted = claims[grantedIndex];
                var winningStore = grantedIndex == 0 ? firstStore : secondStore;
                await winningStore.CompleteAsync(key, granted.ClaimToken!, payload: null, CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                await ContractDisposal.DisposeAsync(secondStore).ConfigureAwait(false);
            }
        }
        finally
        {
            await ContractDisposal.DisposeAsync(firstStore).ConfigureAwait(false);
        }
    }
}
