using LiteBus.Commands.Recurring;

namespace LiteBus.Storage.Testing;

/// <summary>
///     Shared contract tests for recurring command lease implementations.
/// </summary>
/// <remarks>
///     Derived classes provide lease implementations that share one backing table for each test case. Provider-specific
///     hooks age a held lease and observe renewal because <see cref="IRecurringCommandLease" /> exposes only acquisition.
/// </remarks>
public abstract class RecurringCommandLeaseContractTests
{
    /// <summary>
    ///     Creates a recurring command lease implementation isolated for one test case.
    /// </summary>
    /// <returns>The lease implementation under test.</returns>
    /// <remarks>
    ///     Repeated calls within one test must address the same backing table and clock so separately created
    ///     contenders coordinate. Configure timing that lets <see cref="WaitForLeaseRenewalAsync" /> observe a renewal.
    /// </remarks>
    protected abstract IRecurringCommandLease CreateLease();

    /// <summary>
    ///     Makes a held lease eligible for takeover without disposing its handle.
    /// </summary>
    /// <param name="leaseName">The name of the held lease to expire.</param>
    /// <param name="cancellationToken">A token that cancels the provider-specific update.</param>
    /// <returns>A task that completes when another contender can take the lease.</returns>
    /// <remarks>
    ///     The implementation must prevent the current holder's background renewal from immediately reversing the
    ///     expiry. This hook exists because the public lease contract has no operation for forcing expiry.
    /// </remarks>
    protected abstract Task ExpireLeaseAsync(string leaseName, CancellationToken cancellationToken);

    /// <summary>
    ///     Waits until a newly acquired lease has been renewed.
    /// </summary>
    /// <param name="leaseName">The name of the lease whose renewal should be observed.</param>
    /// <param name="cancellationToken">A token that cancels the wait.</param>
    /// <returns>A task that completes after persisted renewal state has advanced.</returns>
    /// <remarks>
    ///     Observe persisted expiry or equivalent provider state with a bounded wait instead of assuming that a fixed
    ///     delay is enough for the background renewal to run.
    /// </remarks>
    protected abstract Task WaitForLeaseRenewalAsync(string leaseName, CancellationToken cancellationToken);

    /// <summary>
    ///     Verifies that one contender acquires a named lease and another cannot acquire it while it is held.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task TryAcquireAsync_WhenNameIsHeld_ShouldReturnNullToSecondContender()
    {
        var firstLease = CreateLease();
        try
        {
            var secondLease = CreateLease();
            try
            {
                var leaseName = "lease-" + Guid.NewGuid().ToString("N");

                var first = await firstLease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                first.Should().NotBeNull();
                await using var configuredFirst = first!.ConfigureAwait(false);

                var second = await secondLease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                second.Should().BeNull();
            }
            finally
            {
                await ContractDisposal.DisposeAsync(secondLease).ConfigureAwait(false);
            }
        }
        finally
        {
            await ContractDisposal.DisposeAsync(firstLease).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that disposing a held lease allows another contender to acquire the same name immediately.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task DisposeAsync_ShouldReleaseLeaseForImmediateReacquisition()
    {
        var firstLease = CreateLease();
        try
        {
            var secondLease = CreateLease();
            try
            {
                var leaseName = "lease-" + Guid.NewGuid().ToString("N");

                var first = await firstLease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                first.Should().NotBeNull();

                await using (first!.ConfigureAwait(false))
                {
                    var blocked = await secondLease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                    blocked.Should().BeNull();
                }

                var reacquired = await secondLease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                reacquired.Should().NotBeNull();
                await using var configuredReacquired = reacquired!.ConfigureAwait(false);
            }
            finally
            {
                await ContractDisposal.DisposeAsync(secondLease).ConfigureAwait(false);
            }
        }
        finally
        {
            await ContractDisposal.DisposeAsync(firstLease).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that a contender can take over a lease after its persisted expiry passes.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task TryAcquireAsync_WhenLeaseExpires_ShouldGrantLeaseToAnotherHolder()
    {
        var firstLease = CreateLease();
        try
        {
            var secondLease = CreateLease();
            try
            {
                var leaseName = "lease-" + Guid.NewGuid().ToString("N");

                var first = await firstLease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                first.Should().NotBeNull();
                await using var configuredFirst = first!.ConfigureAwait(false);

                await ExpireLeaseAsync(leaseName, CancellationToken.None).ConfigureAwait(false);

                var takeover = await secondLease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                takeover.Should().NotBeNull();
                await using var configuredTakeover = takeover!.ConfigureAwait(false);
            }
            finally
            {
                await ContractDisposal.DisposeAsync(secondLease).ConfigureAwait(false);
            }
        }
        finally
        {
            await ContractDisposal.DisposeAsync(firstLease).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that background renewal keeps a live lease unavailable to another contender.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task TryAcquireAsync_AfterRenewal_ShouldKeepLeaseHeld()
    {
        var firstLease = CreateLease();
        try
        {
            var secondLease = CreateLease();
            try
            {
                var leaseName = "lease-" + Guid.NewGuid().ToString("N");

                var first = await firstLease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                first.Should().NotBeNull();
                await using var configuredFirst = first!.ConfigureAwait(false);
                first.LeaseLost.IsCancellationRequested.Should().BeFalse();

                await WaitForLeaseRenewalAsync(leaseName, CancellationToken.None).ConfigureAwait(false);

                var blocked = await secondLease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                blocked.Should().BeNull();
                first.LeaseLost.IsCancellationRequested.Should().BeFalse();
            }
            finally
            {
                await ContractDisposal.DisposeAsync(secondLease).ConfigureAwait(false);
            }
        }
        finally
        {
            await ContractDisposal.DisposeAsync(firstLease).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that graceful asynchronous disposal releases the lease without signalling lease loss.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task DisposeAsync_WhenLeaseIsHeld_ShouldNotSignalLeaseLost()
    {
        var lease = CreateLease();
        try
        {
            var contender = CreateLease();
            try
            {
                var leaseName = "lease-" + Guid.NewGuid().ToString("N");

                var handle = await lease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                handle.Should().NotBeNull();
                await using var configuredHandle = handle!.ConfigureAwait(false);
                handle.LeaseLost.IsCancellationRequested.Should().BeFalse();

                await handle.DisposeAsync().ConfigureAwait(false);

                handle.LeaseLost.IsCancellationRequested.Should().BeFalse();
                var reacquired = await contender.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                reacquired.Should().NotBeNull();
                await using var configuredReacquired = reacquired!.ConfigureAwait(false);
            }
            finally
            {
                await ContractDisposal.DisposeAsync(contender).ConfigureAwait(false);
            }
        }
        finally
        {
            await ContractDisposal.DisposeAsync(lease).ConfigureAwait(false);
        }
    }
}
