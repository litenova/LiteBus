using LiteBus.Messaging.Abstractions;

namespace LiteBus.Storage.Testing;

/// <summary>
///     Shared contract tests for <see cref="IHoldProvider" /> implementations.
/// </summary>
/// <remarks>
///     Derived classes create one client per independent holder scope: every call returns a client whose
///     acquisitions contend with clients from earlier calls, and disposing a client releases every hold it took
///     and tears down its scope. The in-process provider shares one gate pool across clients; a transactional
///     provider gives each client its own connection and transaction so contention is decided by the database.
/// </remarks>
public abstract class HoldProviderContractTests
{
    /// <summary>
    ///     The patience a doomed acquisition waits before the provider reports a conflict.
    /// </summary>
    private static readonly TimeSpan ShortPatience = TimeSpan.FromMilliseconds(250);

    /// <summary>
    ///     The patience a free acquisition is allowed; it succeeds without waiting.
    /// </summary>
    private static readonly TimeSpan LongPatience = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     Creates one holder client contending in the same scope family as clients created by earlier calls.
    /// </summary>
    /// <returns>A task that completes with the new client.</returns>
    protected abstract Task<HoldClient> CreateClientAsync();

    /// <summary>
    ///     Creates a holder client over one provider instance and the scope teardown that runs on disposal.
    /// </summary>
    /// <param name="provider">The hold provider acquiring through the client scope.</param>
    /// <param name="releaseScopeAsync">Tears the scope down after its handles are disposed.</param>
    /// <returns>The holder client.</returns>
    protected static HoldClient CreateHoldClient(IHoldProvider provider, Func<ValueTask> releaseScopeAsync)
    {
        return new HoldClient(
            provider ?? throw new ArgumentNullException(nameof(provider)),
            releaseScopeAsync ?? throw new ArgumentNullException(nameof(releaseScopeAsync)));
    }

    /// <summary>
    ///     Verifies that acquiring no keys succeeds and the handle disposes harmlessly, even twice.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task AcquireAsync_WhenKeysEmpty_ShouldReturnReleasableHandle()
    {
        var client = await CreateClientAsync().ConfigureAwait(false);
        try
        {
            var handle = await client.AcquireAsync(
                new HoldAcquireRequest([], LongPatience, HoldDeclaration.DefaultConflictRefusalCode),
                CancellationToken.None).ConfigureAwait(false);

            await handle.DisposeAsync().ConfigureAwait(false);
            await handle.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            await client.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that two shared holders acquire the same key without waiting for each other.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task AcquireAsync_WhenSharedHoldersOverlap_ShouldBothSucceed()
    {
        var key = CreateKey();
        var first = await CreateClientAsync().ConfigureAwait(false);
        var second = await CreateClientAsync().ConfigureAwait(false);
        try
        {
            await first.AcquireAsync(Request(HoldMode.Shared, key), CancellationToken.None).ConfigureAwait(false);
            await second.AcquireAsync(Request(HoldMode.Shared, key), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            await second.DisposeAsync().ConfigureAwait(false);
            await first.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that an exclusive holder blocks a shared acquisition until it is released.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task AcquireAsync_WhenExclusiveHeld_ShouldBlockSharedUntilReleased()
    {
        var key = CreateKey();
        var holder = await CreateClientAsync().ConfigureAwait(false);
        var waiter = await CreateClientAsync().ConfigureAwait(false);
        HoldClient? retry = null;
        try
        {
            await holder.AcquireAsync(Request(HoldMode.Exclusive, key), CancellationToken.None).ConfigureAwait(false);

            var act = () => waiter.AcquireAsync(
                Request(HoldMode.Shared, key, ShortPatience),
                CancellationToken.None);
            var thrown = await act.Should().ThrowAsync<HoldConflictException>().ConfigureAwait(false);
            thrown.Which.ConflictRefusalCode.Should().Be(HoldDeclaration.DefaultConflictRefusalCode);

            await holder.DisposeAsync().ConfigureAwait(false);
            retry = await CreateClientAsync().ConfigureAwait(false);
            await retry.AcquireAsync(Request(HoldMode.Shared, key), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            if (retry is not null)
            {
                await retry.DisposeAsync().ConfigureAwait(false);
            }

            await waiter.DisposeAsync().ConfigureAwait(false);
            await holder.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that a shared holder blocks an exclusive acquisition until it is released.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task AcquireAsync_WhenSharedHeld_ShouldBlockExclusiveUntilReleased()
    {
        var key = CreateKey();
        var holder = await CreateClientAsync().ConfigureAwait(false);
        var waiter = await CreateClientAsync().ConfigureAwait(false);
        HoldClient? retry = null;
        try
        {
            await holder.AcquireAsync(Request(HoldMode.Shared, key), CancellationToken.None).ConfigureAwait(false);

            var act = () => waiter.AcquireAsync(
                Request(HoldMode.Exclusive, key, ShortPatience),
                CancellationToken.None);
            var thrown = await act.Should().ThrowAsync<HoldConflictException>().ConfigureAwait(false);
            thrown.Which.ConflictRefusalCode.Should().Be(HoldDeclaration.DefaultConflictRefusalCode);

            await holder.DisposeAsync().ConfigureAwait(false);
            retry = await CreateClientAsync().ConfigureAwait(false);
            await retry.AcquireAsync(Request(HoldMode.Exclusive, key), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            if (retry is not null)
            {
                await retry.DisposeAsync().ConfigureAwait(false);
            }

            await waiter.DisposeAsync().ConfigureAwait(false);
            await holder.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that an exclusive holder blocks another exclusive acquisition and reports the custom
    ///     refusal code carried by the waiting request.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task AcquireAsync_WhenExclusiveHeld_ShouldBlockExclusiveWithCustomRefusalCode()
    {
        var key = CreateKey();
        var holder = await CreateClientAsync().ConfigureAwait(false);
        var waiter = await CreateClientAsync().ConfigureAwait(false);
        try
        {
            await holder.AcquireAsync(Request(HoldMode.Exclusive, key), CancellationToken.None).ConfigureAwait(false);

            var act = () => waiter.AcquireAsync(
                new HoldAcquireRequest(
                    [new HoldKey(key, HoldMode.Exclusive)],
                    ShortPatience,
                    "test.hold.custom-conflict"),
                CancellationToken.None);
            var thrown = await act.Should().ThrowAsync<HoldConflictException>().ConfigureAwait(false);

            thrown.Which.ConflictRefusalCode.Should().Be("test.hold.custom-conflict");
            thrown.Which.Keys.Should().ContainSingle().Which.Key.Should().Be(key);
        }
        finally
        {
            await waiter.DisposeAsync().ConfigureAwait(false);
            await holder.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that multi-key acquisitions taken in opposite orders cannot deadlock: the contender times
    ///     out into a conflict, and succeeds on a fresh holder scope after the first holder releases.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task AcquireAsync_WhenMultiKeyOrdersDiffer_ShouldConflictInsteadOfDeadlocking()
    {
        var firstKey = CreateKey();
        var secondKey = CreateKey();
        var holder = await CreateClientAsync().ConfigureAwait(false);
        var waiter = await CreateClientAsync().ConfigureAwait(false);
        HoldClient? retry = null;
        try
        {
            await holder.AcquireAsync(
                new HoldAcquireRequest(
                    [
                        new HoldKey(secondKey, HoldMode.Shared),
                        new HoldKey(firstKey, HoldMode.Shared),
                        new HoldKey(secondKey, HoldMode.Shared),
                    ],
                    LongPatience,
                    HoldDeclaration.DefaultConflictRefusalCode),
                CancellationToken.None).ConfigureAwait(false);

            var act = () => waiter.AcquireAsync(
                new HoldAcquireRequest(
                    [
                        new HoldKey(firstKey, HoldMode.Exclusive),
                        new HoldKey(secondKey, HoldMode.Exclusive),
                    ],
                    ShortPatience,
                    HoldDeclaration.DefaultConflictRefusalCode),
                CancellationToken.None);
            var thrown = await act.Should().ThrowAsync<HoldConflictException>().ConfigureAwait(false);
            thrown.Which.Keys.Should().HaveCount(2);

            await holder.DisposeAsync().ConfigureAwait(false);
            retry = await CreateClientAsync().ConfigureAwait(false);
            await retry.AcquireAsync(
                new HoldAcquireRequest(
                    [
                        new HoldKey(secondKey, HoldMode.Exclusive),
                        new HoldKey(firstKey, HoldMode.Exclusive),
                    ],
                    LongPatience,
                    HoldDeclaration.DefaultConflictRefusalCode),
                CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            if (retry is not null)
            {
                await retry.DisposeAsync().ConfigureAwait(false);
            }

            await waiter.DisposeAsync().ConfigureAwait(false);
            await holder.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that a cancelled acquisition observes cancellation instead of acquiring or conflicting.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task AcquireAsync_WhenCallerCancels_ShouldPropagateCancellation()
    {
        var key = CreateKey();
        var client = await CreateClientAsync().ConfigureAwait(false);
        try
        {
            using var cancelled = new CancellationTokenSource();
            await cancelled.CancelAsync().ConfigureAwait(false);

            var act = () => client.AcquireAsync(
                Request(HoldMode.Exclusive, key, LongPatience),
                cancelled.Token);

            await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
        }
        finally
        {
            await client.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Builds a hold key unique to one test case so parallel runs never contend on the same key.
    /// </summary>
    /// <returns>A unique hold key.</returns>
    private static string CreateKey()
    {
        return $"hold-{Guid.NewGuid():N}";
    }

    /// <summary>
    ///     Builds a single-key acquisition request with the default conflict refusal code.
    /// </summary>
    /// <param name="mode">The acquisition mode for the key.</param>
    /// <param name="key">The hold key to acquire.</param>
    /// <param name="patience">The maximum time to wait; defaults to the long patience.</param>
    /// <returns>The acquisition request.</returns>
    private static HoldAcquireRequest Request(HoldMode mode, string key, TimeSpan? patience = null)
    {
        return new HoldAcquireRequest(
            [new HoldKey(key, mode)],
            patience ?? LongPatience,
            HoldDeclaration.DefaultConflictRefusalCode);
    }

    /// <summary>
    ///     One holder scope: acquires holds through one provider instance and releases them, then tears the
    ///     scope down, on disposal.
    /// </summary>
    protected sealed class HoldClient : IAsyncDisposable
    {
        /// <summary>
        ///     The hold provider acquiring through this scope.
        /// </summary>
        private readonly IHoldProvider _provider;

        /// <summary>
        ///     Tears the holder scope down after its handles are disposed (for example, ends its transaction).
        /// </summary>
        private readonly Func<ValueTask> _releaseScopeAsync;

        /// <summary>
        ///     The handles acquired through this client, in acquisition order.
        /// </summary>
        private readonly List<IAsyncDisposable> _handles = [];

        /// <summary>
        ///     Whether disposal already ran; disposal is idempotent because tests release holders mid-test and
        ///     dispose again in a finally block.
        /// </summary>
        private bool _disposed;

        /// <summary>
        ///     Initializes a new instance of the <see cref="HoldClient" /> class.
        /// </summary>
        /// <param name="provider">The hold provider acquiring through this scope.</param>
        /// <param name="releaseScopeAsync">Tears the scope down after its handles are disposed.</param>
        internal HoldClient(IHoldProvider provider, Func<ValueTask> releaseScopeAsync)
        {
            _provider = provider;
            _releaseScopeAsync = releaseScopeAsync;
        }

        /// <summary>
        ///     Acquires holds through this scope's provider and tracks the handle for release on disposal.
        /// </summary>
        /// <param name="request">The hold acquisition request.</param>
        /// <param name="cancellationToken">The cancellation token for the acquisition attempt.</param>
        /// <returns>The acquired hold handle.</returns>
        public async Task<IAsyncDisposable> AcquireAsync(
            HoldAcquireRequest request,
            CancellationToken cancellationToken = default)
        {
            var handle = await _provider.AcquireAsync(request, cancellationToken).ConfigureAwait(false);
            _handles.Add(handle);
            return handle;
        }

        /// <summary>
        ///     Disposes every tracked handle in reverse acquisition order, then tears the scope down.
        /// </summary>
        /// <returns>A task that represents the asynchronous disposal.</returns>
        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            for (var index = _handles.Count - 1; index >= 0; index--)
            {
                await _handles[index].DisposeAsync().ConfigureAwait(false);
            }

            _handles.Clear();
            await _releaseScopeAsync().ConfigureAwait(false);
        }
    }
}
