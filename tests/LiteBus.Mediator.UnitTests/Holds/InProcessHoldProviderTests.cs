using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Holds;
using LiteBus.Testing;

namespace LiteBus.Mediator.UnitTests.Holds;

/// <summary>
///     Verifies that the in-process hold provider overlaps shared holders, excludes exclusive ones, reports
///     conflicts with the declaration's code, honors cancellation, and releases partial multi-key acquisitions.
/// </summary>
[Collection("Sequential")]
public sealed class InProcessHoldProviderTests : LiteBusTestBase
{
    /// <summary>
    ///     The patience the tests allow a doomed acquisition before expecting the conflict.
    /// </summary>
    private static readonly TimeSpan ShortPatience = TimeSpan.FromMilliseconds(50);

    /// <summary>
    ///     The patience the tests allow a free acquisition, which succeeds immediately.
    /// </summary>
    private static readonly TimeSpan LongPatience = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     Verifies that two shared holders acquire the same key without waiting.
    /// </summary>
    [Fact]
    public async Task Two_shared_holders_overlap_on_one_key()
    {
        var provider = new InProcessHoldProvider();

        var first = await provider
            .AcquireAsync(new HoldAcquireRequest([new HoldKey("ledger", HoldMode.Shared)], LongPatience, HoldDeclaration.DefaultConflictRefusalCode), CancellationToken.None)
            .ConfigureAwait(false);
        var second = await provider
            .AcquireAsync(new HoldAcquireRequest([new HoldKey("ledger", HoldMode.Shared)], LongPatience, HoldDeclaration.DefaultConflictRefusalCode), CancellationToken.None)
            .ConfigureAwait(false);

        await first.DisposeAsync().ConfigureAwait(false);
        await second.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that an exclusive holder blocks a shared acquisition until it leaves.
    /// </summary>
    [Fact]
    public async Task An_exclusive_hold_blocks_a_shared_acquisition_until_released()
    {
        var provider = new InProcessHoldProvider();

        var exclusive = await provider
            .AcquireAsync(new HoldAcquireRequest([new HoldKey("ledger", HoldMode.Exclusive)], LongPatience, HoldDeclaration.DefaultConflictRefusalCode), CancellationToken.None)
            .ConfigureAwait(false);

        try
        {
            var act = () => provider.AcquireAsync(
                new HoldAcquireRequest([new HoldKey("ledger", HoldMode.Shared)], ShortPatience, HoldDeclaration.DefaultConflictRefusalCode),
                CancellationToken.None);

            var thrown = await act.Should().ThrowAsync<HoldConflictException>().ConfigureAwait(false);
            thrown.Which.ConflictRefusalCode.Should().Be(HoldDeclaration.DefaultConflictRefusalCode);
            thrown.Which.Keys.Should().HaveCount(1);
        }
        finally
        {
            await exclusive.DisposeAsync().ConfigureAwait(false);
        }

        var shared = await provider
            .AcquireAsync(new HoldAcquireRequest([new HoldKey("ledger", HoldMode.Shared)], LongPatience, HoldDeclaration.DefaultConflictRefusalCode), CancellationToken.None)
            .ConfigureAwait(false);

        await shared.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that a shared holder blocks an exclusive acquisition until it leaves.
    /// </summary>
    [Fact]
    public async Task A_shared_hold_blocks_an_exclusive_acquisition_until_released()
    {
        var provider = new InProcessHoldProvider();

        var shared = await provider
            .AcquireAsync(new HoldAcquireRequest([new HoldKey("ledger", HoldMode.Shared)], LongPatience, HoldDeclaration.DefaultConflictRefusalCode), CancellationToken.None)
            .ConfigureAwait(false);

        try
        {
            var act = () => provider.AcquireAsync(
                new HoldAcquireRequest([new HoldKey("ledger", HoldMode.Exclusive)], ShortPatience, HoldDeclaration.DefaultConflictRefusalCode),
                CancellationToken.None);

            await act.Should().ThrowAsync<HoldConflictException>().ConfigureAwait(false);
        }
        finally
        {
            await shared.DisposeAsync().ConfigureAwait(false);
        }

        var exclusive = await provider
            .AcquireAsync(new HoldAcquireRequest([new HoldKey("ledger", HoldMode.Exclusive)], LongPatience, HoldDeclaration.DefaultConflictRefusalCode), CancellationToken.None)
            .ConfigureAwait(false);

        await exclusive.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that an exclusive holder blocks another exclusive acquisition until it leaves.
    /// </summary>
    [Fact]
    public async Task An_exclusive_hold_blocks_another_exclusive_acquisition_until_released()
    {
        var provider = new InProcessHoldProvider();

        var first = await provider
            .AcquireAsync(new HoldAcquireRequest([new HoldKey("ledger", HoldMode.Exclusive)], LongPatience, HoldDeclaration.DefaultConflictRefusalCode), CancellationToken.None)
            .ConfigureAwait(false);

        try
        {
            var act = () => provider.AcquireAsync(
                new HoldAcquireRequest([new HoldKey("ledger", HoldMode.Exclusive)], ShortPatience, "test.hold.busy"),
                CancellationToken.None);

            var thrown = await act.Should().ThrowAsync<HoldConflictException>().ConfigureAwait(false);
            thrown.Which.ConflictRefusalCode.Should().Be("test.hold.busy");
        }
        finally
        {
            await first.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that a failed multi-key acquisition releases the keys it already took.
    /// </summary>
    [Fact]
    public async Task A_failed_multi_key_acquisition_releases_the_keys_it_already_took()
    {
        var provider = new InProcessHoldProvider();

        var blocker = await provider
            .AcquireAsync(new HoldAcquireRequest([new HoldKey("taken", HoldMode.Shared)], LongPatience, HoldDeclaration.DefaultConflictRefusalCode), CancellationToken.None)
            .ConfigureAwait(false);

        try
        {
            var act = () => provider.AcquireAsync(
                new HoldAcquireRequest([new HoldKey("free", HoldMode.Shared), new HoldKey("taken", HoldMode.Exclusive)], ShortPatience, HoldDeclaration.DefaultConflictRefusalCode),
                CancellationToken.None);

            await act.Should().ThrowAsync<HoldConflictException>().ConfigureAwait(false);
        }
        finally
        {
            await blocker.DisposeAsync().ConfigureAwait(false);
        }

        var freed = await provider
            .AcquireAsync(new HoldAcquireRequest([new HoldKey("free", HoldMode.Shared)], LongPatience, HoldDeclaration.DefaultConflictRefusalCode), CancellationToken.None)
            .ConfigureAwait(false);

        await freed.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that a cancelled acquisition observes cancellation instead of acquiring.
    /// </summary>
    [Fact]
    public async Task A_cancelled_acquisition_observes_cancellation()
    {
        var provider = new InProcessHoldProvider();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync().ConfigureAwait(false);

        var act = () => provider.AcquireAsync(
            new HoldAcquireRequest([new HoldKey("ledger", HoldMode.Exclusive)], LongPatience, HoldDeclaration.DefaultConflictRefusalCode),
            cancelled.Token);

        await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that acquiring no keys returns a lease that disposes harmlessly, even twice.
    /// </summary>
    [Fact]
    public async Task Acquiring_no_keys_returns_a_lease_that_disposes_harmlessly()
    {
        var provider = new InProcessHoldProvider();

        var lease = await provider
            .AcquireAsync(new HoldAcquireRequest([], LongPatience, HoldDeclaration.DefaultConflictRefusalCode), CancellationToken.None)
            .ConfigureAwait(false);

        await lease.DisposeAsync().ConfigureAwait(false);
        await lease.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that mutating hold declaration properties with invalid values through a with-expression throws.
    /// </summary>
    [Fact]
    public void HoldDeclaration_with_invalid_patience_or_code_throws()
    {
        var declaration = HoldDeclaration.None();

        var badPatience = () => declaration with { Patience = TimeSpan.Zero };
        var badCode = () => declaration with { ConflictRefusalCode = "   " };

        badPatience.Should().Throw<ArgumentOutOfRangeException>();
        badCode.Should().Throw<ArgumentException>();
    }
}
