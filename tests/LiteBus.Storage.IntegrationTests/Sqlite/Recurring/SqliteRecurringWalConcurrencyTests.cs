using LiteBus.Commands.Recurring.Storage.Sqlite;
using LiteBus.Storage.IntegrationTests.Sqlite.Commands;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Recurring;

/// <summary>
///     Verifies recurring lease coordination and renewal across independent SQLite WAL connections.
/// </summary>
public sealed class SqliteRecurringWalConcurrencyTests
{
    /// <summary>
    ///     Verifies that eight independent contenders competing for one lease produce exactly one holder.
    /// </summary>
    /// <returns>A task that completes after the winning handle releases the lease.</returns>
    [Fact]
    public async Task TryAcquireAsync_WhenWalWorkersRace_ShouldGrantExactlyOneLease()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var options = new SqliteRecurringLeaseOptions
            {
                LeaseDuration = TimeSpan.FromSeconds(60),
                RenewInterval = TimeSpan.FromSeconds(30)
            };
            var pragmas = CreateWalPragmas();
            var factories = new SqliteConnectionFactory[8];
            var leases = new SqliteRecurringCommandLease[8];

            try
            {
                for (var index = 0; index < factories.Length; index++)
                {
                    factories[index] = database.CreateFactory(pragmas);
                    leases[index] = new SqliteRecurringCommandLease(factories[index], options);
                }

                await SqliteRecurringLeaseSchema.EnsureAsync(factories[0], options).ConfigureAwait(false);
                (await database.ExecuteScalarAsync("PRAGMA journal_mode;").ConfigureAwait(false)).Should().Be("wal");
                const string leaseName = "wal-single-flight";
                var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var attempts = leases.Select(lease => Task.Run(
                    async () =>
                    {
                        await start.Task.ConfigureAwait(false);
                        return await lease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                    })).ToArray();

                start.SetResult();
                var handles = await Task.WhenAll(attempts).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);

                handles.Should().ContainSingle(handle => handle != null);
                handles.Count(handle => handle is null).Should().Be(7);
                var winner = handles.Single(handle => handle is not null)!;
                winner.LeaseLost.IsCancellationRequested.Should().BeFalse();
                (await CountRowsAsync(database, options.TableName).ConfigureAwait(false)).Should().Be(1);

                await winner.DisposeAsync().ConfigureAwait(false);

                winner.LeaseLost.IsCancellationRequested.Should().BeFalse();
                (await CountRowsAsync(database, options.TableName).ConfigureAwait(false)).Should().Be(0);
            }
            finally
            {
                foreach (var factory in factories)
                {
                    if (factory is not null)
                    {
                        await factory.DisposeAsync().ConfigureAwait(false);
                    }
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that background renewal pushes the persisted expiry forward and graceful disposal still releases it.
    /// </summary>
    /// <returns>A task that completes after the renewed lease is released and reacquired.</returns>
    [Fact]
    public async Task TryAcquireAsync_AfterWalRenewal_ShouldExtendExpiryAndDisposeCleanly()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var options = CreateOptions();
            var pragmas = CreateWalPragmas();
            var holderFactory = database.CreateFactory(pragmas);
            await using (holderFactory.ConfigureAwait(false))
            {
                var contenderFactory = database.CreateFactory(pragmas);
                await using (contenderFactory.ConfigureAwait(false))
                {
                    var holderLease = new SqliteRecurringCommandLease(holderFactory, options);
                    var contenderLease = new SqliteRecurringCommandLease(contenderFactory, options);
                    await SqliteRecurringLeaseSchema.EnsureAsync(holderFactory, options).ConfigureAwait(false);
                    const string leaseName = "wal-renewal";

                    var handle = await holderLease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                    handle.Should().NotBeNull();
                    await using (handle!.ConfigureAwait(false))
                    {
                        var initialExpiry = await ReadExpiryAsync(database, options.TableName, leaseName).ConfigureAwait(false);

                        await WaitUntilAsync(
                                async () => (await ReadExpiryAsync(database, options.TableName, leaseName).ConfigureAwait(false)) > initialExpiry,
                                TimeSpan.FromSeconds(10))
                            .ConfigureAwait(false);

                        var blocked = await contenderLease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                        blocked.Should().BeNull();
                        handle.LeaseLost.IsCancellationRequested.Should().BeFalse();

                        await handle.DisposeAsync().ConfigureAwait(false);

                        handle.LeaseLost.IsCancellationRequested.Should().BeFalse();
                        (await CountRowsAsync(database, options.TableName).ConfigureAwait(false)).Should().Be(0);
                        var reacquired = await contenderLease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                        reacquired.Should().NotBeNull();
                        await using (reacquired!.ConfigureAwait(false))
                        {
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that disposing a held WAL lease never signals loss and permits immediate reacquisition.
    /// </summary>
    /// <returns>A task that completes after the replacement handle is released.</returns>
    [Fact]
    public async Task DisposeAsync_WhenWalLeaseIsHeld_ShouldNotSignalLeaseLost()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var options = CreateOptions();
            var pragmas = CreateWalPragmas();
            var firstFactory = database.CreateFactory(pragmas);
            await using (firstFactory.ConfigureAwait(false))
            {
                var secondFactory = database.CreateFactory(pragmas);
                await using (secondFactory.ConfigureAwait(false))
                {
                    var firstLease = new SqliteRecurringCommandLease(firstFactory, options);
                    var secondLease = new SqliteRecurringCommandLease(secondFactory, options);
                    await SqliteRecurringLeaseSchema.EnsureAsync(firstFactory, options).ConfigureAwait(false);
                    const string leaseName = "wal-graceful-release";

                    var handle = await firstLease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                    handle.Should().NotBeNull();
                    await using (handle!.ConfigureAwait(false))
                    {
                        handle.LeaseLost.IsCancellationRequested.Should().BeFalse();

                        await handle.DisposeAsync().ConfigureAwait(false);

                        handle.LeaseLost.IsCancellationRequested.Should().BeFalse();
                        (await CountRowsAsync(database, options.TableName).ConfigureAwait(false)).Should().Be(0);
                        var reacquired = await secondLease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                        reacquired.Should().NotBeNull();
                        await using (reacquired!.ConfigureAwait(false))
                        {
                            reacquired.LeaseLost.IsCancellationRequested.Should().BeFalse();
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    ///     Creates lease timing that renews well before expiry while keeping each test bounded.
    /// </summary>
    /// <returns>The recurring lease options.</returns>
    private static SqliteRecurringLeaseOptions CreateOptions()
    {
        return new SqliteRecurringLeaseOptions
        {
            LeaseDuration = TimeSpan.FromSeconds(2),
            RenewInterval = TimeSpan.FromMilliseconds(100)
        };
    }

    /// <summary>
    ///     Creates retry settings that allow independent factories to contend through SQLite WAL locking.
    /// </summary>
    /// <returns>The pragma settings used by worker factories.</returns>
    private static SqlitePragmaOptions CreateWalPragmas()
    {
        return new SqlitePragmaOptions
        {
            JournalMode = SqliteJournalMode.Wal,
            EnableInProcessWriteGate = false,
            BusyTimeoutMs = 10_000,
            MaxRetryAttempts = 20,
            InitialRetryDelay = TimeSpan.FromMilliseconds(5),
            MaxRetryDelay = TimeSpan.FromMilliseconds(100)
        };
    }

    /// <summary>
    ///     Reads the persisted expiry ticks for one lease.
    /// </summary>
    /// <param name="database">The temporary database.</param>
    /// <param name="tableName">The lease table name.</param>
    /// <param name="leaseName">The lease row name.</param>
    /// <returns>The persisted UTC tick deadline.</returns>
    private static async Task<long> ReadExpiryAsync(SqliteTestDatabase database, string tableName, string leaseName)
    {
        var result = await database.ExecuteScalarAsync(
                $"SELECT expires_at FROM {SqliteIdentifier.Quote(tableName)} WHERE lease_name = '{leaseName}';")
            .ConfigureAwait(false);
        result.Should().NotBeNull();
        return Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Counts rows in the lease table through an independent connection.
    /// </summary>
    /// <param name="database">The temporary database.</param>
    /// <param name="tableName">The lease table name.</param>
    /// <returns>The number of persisted lease rows.</returns>
    private static async Task<long> CountRowsAsync(SqliteTestDatabase database, string tableName)
    {
        var result = await database.ExecuteScalarAsync($"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(tableName)};")
            .ConfigureAwait(false);
        return Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Polls a persistence condition until it becomes true or the bounded timeout expires.
    /// </summary>
    /// <param name="condition">The asynchronous condition to observe.</param>
    /// <param name="timeout">The maximum time to wait for the condition.</param>
    /// <returns>A task that completes when the condition is observed.</returns>
    private static async Task WaitUntilAsync(Func<Task<bool>> condition, TimeSpan timeout)
    {
        using var cancellation = new CancellationTokenSource(timeout);
        while (!await condition().ConfigureAwait(false))
        {
            cancellation.Token.ThrowIfCancellationRequested();
            await Task.Delay(TimeSpan.FromMilliseconds(10), cancellation.Token).ConfigureAwait(false);
        }
    }
}
