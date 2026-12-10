using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.PostgreSql.Holds;
using Npgsql;

namespace LiteBus.Storage.UnitTests.Holds;

/// <summary>
///     Covers the PostgreSQL hold provider lock ordering, lock functions, patience timeout, and transaction binding.
/// </summary>
public sealed class PostgreSqlHoldProviderTests
{
    [Fact]
    public async Task AcquireAsync_WhenKeysEmpty_ShouldReturnReleasableHandleWithoutExecuting()
    {
        var calls = 0;
        var provider = new PostgreSqlHoldProvider(
            null,
            (request, token) =>
            {
                calls++;
                return Task.CompletedTask;
            });

        var handle = await provider
            .AcquireAsync(new HoldAcquireRequest([], TimeSpan.FromSeconds(1), HoldDeclaration.DefaultConflictRefusalCode), CancellationToken.None)
            .ConfigureAwait(false);

        calls.Should().Be(0);
        await handle.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task AcquireAsync_WhenKeysUnordered_ShouldAcquireOrdinallyWithExclusiveFirst()
    {
        var executed = new List<string>();
        var provider = new PostgreSqlHoldProvider(
            null,
            (request, token) =>
            {
                executed.Add(request.Key.Key + ":" + request.Key.Mode);
                return Task.CompletedTask;
            });

        var keys = new List<HoldKey>
        {
            new("order-2", HoldMode.Shared),
            new("order-1", HoldMode.Exclusive),
            new("order-1", HoldMode.Shared),
            new("order-2", HoldMode.Shared),
        };

        var handle = await provider
            .AcquireAsync(new HoldAcquireRequest(keys, TimeSpan.FromSeconds(1), HoldDeclaration.DefaultConflictRefusalCode), CancellationToken.None)
            .ConfigureAwait(false);

        executed.Should().Equal("order-1:Exclusive", "order-1:Shared", "order-2:Shared");
        await handle.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task AcquireAsync_WhenModesDiffer_ShouldUseTransactionScopedLockFunctionPerMode()
    {
        var statements = new List<string>();
        var provider = new PostgreSqlHoldProvider(
            null,
            (request, token) =>
            {
                statements.Add(request.CommandText);
                return Task.CompletedTask;
            });

        var keys = new List<HoldKey>
        {
            new("shared-key", HoldMode.Shared),
            new("exclusive-key", HoldMode.Exclusive),
        };

        var handle = await provider
            .AcquireAsync(new HoldAcquireRequest(keys, TimeSpan.FromSeconds(1), HoldDeclaration.DefaultConflictRefusalCode), CancellationToken.None)
            .ConfigureAwait(false);

        statements.Should().Equal(
            "SELECT pg_advisory_xact_lock(@key1, @key2);",
            "SELECT pg_advisory_xact_lock_shared(@key1, @key2);");
        await handle.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task AcquireAsync_WhenAcquiring_ShouldReuseStableAdvisoryLockKeys()
    {
        PostgreSqlHoldLockRequest? captured = null;
        var provider = new PostgreSqlHoldProvider(
            null,
            (request, token) =>
            {
                captured = request;
                return Task.CompletedTask;
            });

        var handle = await provider
            .AcquireAsync(
                new HoldAcquireRequest(
                    [new HoldKey("orders-42", HoldMode.Exclusive)],
                    TimeSpan.FromSeconds(1),
                    HoldDeclaration.DefaultConflictRefusalCode),
                CancellationToken.None)
            .ConfigureAwait(false);

        var (key1, key2) = PostgreSqlAdvisoryLockScope.CreateLockKeys("orders-42");
        captured.Should().NotBeNull();
        captured!.Key1.Should().Be(key1);
        captured.Key2.Should().Be(key2);
        await handle.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task AcquireAsync_WhenPatienceExpires_ShouldThrowHoldConflictWithRefusalCode()
    {
        var provider = new PostgreSqlHoldProvider(
            null,
            static async (request, token) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
            });

        var act = () => provider.AcquireAsync(
            new HoldAcquireRequest(
                [new HoldKey("contended-key", HoldMode.Exclusive)],
                TimeSpan.FromMilliseconds(100),
                "litebus.hold.conflict"),
            CancellationToken.None);

        var thrown = await act.Should().ThrowAsync<HoldConflictException>().ConfigureAwait(false);
        thrown.Which.ConflictRefusalCode.Should().Be("litebus.hold.conflict");
        thrown.Which.Keys.Should().ContainSingle().Which.Key.Should().Be("contended-key");
    }

    [Fact]
    public async Task AcquireAsync_WhenCallerCancels_ShouldPropagateCancellation()
    {
        var provider = new PostgreSqlHoldProvider(
            null,
            static (request, token) =>
            {
                token.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            });

        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync().ConfigureAwait(false);

        var act = () => provider.AcquireAsync(
            new HoldAcquireRequest(
                [new HoldKey("cancelled-key", HoldMode.Exclusive)],
                TimeSpan.FromSeconds(5),
                HoldDeclaration.DefaultConflictRefusalCode),
            canceled.Token);

        await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
    }

    [Fact]
    public async Task AcquireAsync_WhenNoAmbientTransaction_ShouldThrowInvalidOperation()
    {
        var provider = new PostgreSqlHoldProvider(new InactivePostgreSqlTransactionProvider());

        var act = () => provider.AcquireAsync(
            new HoldAcquireRequest(
                [new HoldKey("orders-42", HoldMode.Exclusive)],
                TimeSpan.FromSeconds(1),
                HoldDeclaration.DefaultConflictRefusalCode),
            CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
    }

    [Fact]
    public void OrderHoldKeys_WhenKeysUnordered_ShouldSortOrdinallyWithExclusiveFirst()
    {
        var keys = new List<HoldKey>
        {
            new("b", HoldMode.Shared),
            new("a", HoldMode.Shared),
            new("a", HoldMode.Exclusive),
            new("a", HoldMode.Exclusive),
        };

        var ordered = PostgreSqlHoldProvider.OrderHoldKeys(keys);

        ordered.Select(key => key.Key + ":" + key.Mode)
            .Should()
            .Equal("a:Exclusive", "a:Shared", "b:Shared");
    }

    [Fact]
    public void BuildLockCommandText_WhenExclusive_ShouldUseTransactionScopedExclusiveLock()
    {
        PostgreSqlHoldProvider.BuildLockCommandText(HoldMode.Exclusive)
            .Should()
            .Be("SELECT pg_advisory_xact_lock(@key1, @key2);");
    }

    [Fact]
    public void BuildLockCommandText_WhenShared_ShouldUseTransactionScopedSharedLock()
    {
        PostgreSqlHoldProvider.BuildLockCommandText(HoldMode.Shared)
            .Should()
            .Be("SELECT pg_advisory_xact_lock_shared(@key1, @key2);");
    }

    private sealed class InactivePostgreSqlTransactionProvider : IPostgreSqlTransactionProvider
    {
        public bool TryGetCurrent(
            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out NpgsqlConnection? connection,
            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out NpgsqlTransaction? transaction)
        {
            connection = null;
            transaction = null;
            return false;
        }
    }
}
