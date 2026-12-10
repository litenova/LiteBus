using LiteBus.Commands;
using LiteBus.Commands.Storage.Sqlite;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Commands;

/// <summary>
///     Verifies SQLite unit-of-work enlistment and idempotency behavior across independent WAL connections.
/// </summary>
public sealed class SqliteUnitOfWorkAndIdempotencyTests
{
    /// <summary>
    ///     Verifies that the command builders register one scoped unit of work and an enlistable idempotency store.
    /// </summary>
    /// <returns>A task that completes after the scoped registrations are asserted.</returns>
    [Fact]
    public async Task UseSqliteUnitOfWorkAndIdempotencyStore_ShouldRegisterTransactionalServices()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();
                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var provider = BuildProvider(factory, options);
                await using (provider.ConfigureAwait(false))
                {
                    using var scope = provider.CreateScope();
                    var unitOfWork = scope.ServiceProvider.GetRequiredService<SqliteUnitOfWork>();
                    var transactionProvider = scope.ServiceProvider.GetRequiredService<ISqliteTransactionProvider>();
                    var store = scope.ServiceProvider.GetRequiredService<IIdempotencyStore>();

                    transactionProvider.Should().BeSameAs(unitOfWork);
                    store.Should().BeOfType<SqliteTransactionalIdempotencyStore>();
                    (store is ISeparatelyCommittedIdempotencyStore).Should().BeFalse();
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that the business row and completed idempotency record become visible together after commit.
    /// </summary>
    /// <returns>A task that completes after an independent connection observes the committed rows.</returns>
    [Fact]
    public async Task CommitAsync_ShouldCommitBusinessAndIdempotencyWritesAtomically()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();
                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);
                await database.ExecuteNonQueryAsync("CREATE TABLE business_rows (id INTEGER PRIMARY KEY);").ConfigureAwait(false);

                var provider = BuildProvider(factory, options);
                await using (provider.ConfigureAwait(false))
                {
                    using var scope = provider.CreateScope();
                    var unitOfWork = scope.ServiceProvider.GetRequiredService<SqliteUnitOfWork>();
                    var store = scope.ServiceProvider.GetRequiredService<IIdempotencyStore>();
                    const string key = "commit-atomic";

                    await unitOfWork.BeginAsync().ConfigureAwait(false);
                    var claim = await store.TryClaimAsync(key, "fingerprint", CancellationToken.None).ConfigureAwait(false);
                    claim.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
                    await InsertBusinessRowAsync(unitOfWork).ConfigureAwait(false);
                    await store.CompleteAsync(key, claim.ClaimToken!, "committed-payload", CancellationToken.None).ConfigureAwait(false);

                    (await CountAsync(database, "SELECT COUNT(*) FROM business_rows;").ConfigureAwait(false)).Should().Be(0);
                    (await CountAsync(
                            database,
                            $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.TableName)} WHERE idempotency_key = 'commit-atomic';")
                        .ConfigureAwait(false)).Should().Be(0);

                    await unitOfWork.CommitAsync().ConfigureAwait(false);

                    (await CountAsync(database, "SELECT COUNT(*) FROM business_rows;").ConfigureAwait(false)).Should().Be(1);
                    (await CountAsync(
                            database,
                            $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.TableName)} WHERE idempotency_key = 'commit-atomic' AND is_completed = 1 AND payload = 'committed-payload' AND completed_at IS NOT NULL;")
                        .ConfigureAwait(false)).Should().Be(1);
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that rollback removes both the business row and the unsettled idempotency claim.
    /// </summary>
    /// <returns>A task that completes after a fresh claim succeeds on the rolled-back key.</returns>
    [Fact]
    public async Task RollbackAsync_ShouldDiscardBusinessAndIdempotencyWritesTogether()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();
                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);
                await database.ExecuteNonQueryAsync("CREATE TABLE business_rows (id INTEGER PRIMARY KEY);").ConfigureAwait(false);

                var provider = BuildProvider(factory, options);
                await using (provider.ConfigureAwait(false))
                {
                    using var scope = provider.CreateScope();
                    var unitOfWork = scope.ServiceProvider.GetRequiredService<SqliteUnitOfWork>();
                    var store = scope.ServiceProvider.GetRequiredService<IIdempotencyStore>();
                    const string key = "rollback-atomic";

                    await unitOfWork.BeginAsync().ConfigureAwait(false);
                    var rolledBackClaim = await store.TryClaimAsync(key, "fingerprint", CancellationToken.None).ConfigureAwait(false);
                    rolledBackClaim.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
                    await InsertBusinessRowAsync(unitOfWork).ConfigureAwait(false);
                    await store.CompleteAsync(key, rolledBackClaim.ClaimToken!, "rolled-back-payload", CancellationToken.None)
                        .ConfigureAwait(false);

                    (await CountAsync(database, "SELECT COUNT(*) FROM business_rows;").ConfigureAwait(false)).Should().Be(0);
                    (await CountAsync(
                            database,
                            $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.TableName)} WHERE idempotency_key = 'rollback-atomic';")
                        .ConfigureAwait(false)).Should().Be(0);

                    await unitOfWork.RollbackAsync().ConfigureAwait(false);

                    (await CountAsync(database, "SELECT COUNT(*) FROM business_rows;").ConfigureAwait(false)).Should().Be(0);
                    (await CountAsync(
                            database,
                            $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.TableName)} WHERE idempotency_key = 'rollback-atomic';")
                        .ConfigureAwait(false)).Should().Be(0);

                    await unitOfWork.BeginAsync().ConfigureAwait(false);
                    var retry = await store.TryClaimAsync(key, "fingerprint", CancellationToken.None).ConfigureAwait(false);
                    retry.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
                    retry.ClaimToken.Should().NotBe(rolledBackClaim.ClaimToken);
                    await unitOfWork.RollbackAsync().ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that independent workers racing through WAL grant one claim and report every other caller in flight.
    /// </summary>
    /// <returns>A task that completes after all workers have attempted the same key.</returns>
    [Fact]
    public async Task TryClaimAsync_WhenIndependentWalWorkersRace_ShouldGrantExactlyOneClaim()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var pragmas = CreateWalPragmas();
            var options = new SqliteIdempotencyStoreOptions();
            var factories = new SqliteConnectionFactory[8];
            var stores = new SqliteIdempotencyStore[8];

            try
            {
                for (var index = 0; index < factories.Length; index++)
                {
                    factories[index] = database.CreateFactory(pragmas);
                    stores[index] = new SqliteIdempotencyStore(factories[index], options);
                }

                await SqliteIdempotencySchema.EnsureAsync(factories[0], options).ConfigureAwait(false);
                (await database.ExecuteScalarAsync("PRAGMA journal_mode;").ConfigureAwait(false)).Should().Be("wal");
                const string key = "wal-race";
                var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var attempts = stores.Select(store => Task.Run(
                    async () =>
                    {
                        await start.Task.ConfigureAwait(false);
                        return await store.TryClaimAsync(key, fingerprint: null, CancellationToken.None).ConfigureAwait(false);
                    })).ToArray();

                start.SetResult();
                var claims = await Task.WhenAll(attempts).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);

                claims.Should().ContainSingle(claim => claim.Outcome == IdempotencyClaimOutcome.Granted);
                claims.Count(claim => claim.Outcome == IdempotencyClaimOutcome.InFlight).Should().Be(7);
                (await CountAsync(
                        database,
                        $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.TableName)} WHERE idempotency_key = '{key}';")
                    .ConfigureAwait(false)).Should().Be(1);

                var winnerIndex = Array.FindIndex(claims, claim => claim.Outcome == IdempotencyClaimOutcome.Granted);
                await stores[winnerIndex].CompleteAsync(key, claims[winnerIndex].ClaimToken!, "wal-payload", CancellationToken.None)
                    .ConfigureAwait(false);

                var replays = await Task.WhenAll(stores.Select(store =>
                    store.TryClaimAsync(key, fingerprint: null, CancellationToken.None)))
                    .WaitAsync(TimeSpan.FromSeconds(30))
                    .ConfigureAwait(false);
                replays.Should().OnlyContain(claim => claim.Outcome == IdempotencyClaimOutcome.AlreadyCompleted);
                replays.Should().OnlyContain(claim => claim.Payload == "wal-payload");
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
    ///     Verifies that an expired claim has one compare-and-swap takeover winner and fences the abandoned token.
    /// </summary>
    /// <returns>A task that completes after stale settlement attempts leave the winning payload intact.</returns>
    [Fact]
    public async Task TryClaimAsync_WhenExpiredClaimHasConcurrentTakeovers_ShouldFenceTheStaleToken()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var pragmas = CreateWalPragmas();
            var options = new SqliteIdempotencyStoreOptions { ClaimTimeout = TimeSpan.FromMinutes(1) };
            var originalFactory = database.CreateFactory(pragmas);
            await using (originalFactory.ConfigureAwait(false))
            {
                var firstFactory = database.CreateFactory(pragmas);
                await using (firstFactory.ConfigureAwait(false))
                {
                    var secondFactory = database.CreateFactory(pragmas);
                    await using (secondFactory.ConfigureAwait(false))
                    {
                        var originalStore = new SqliteIdempotencyStore(originalFactory, options);
                        var firstStore = new SqliteIdempotencyStore(firstFactory, options);
                        var secondStore = new SqliteIdempotencyStore(secondFactory, options);
                        await SqliteIdempotencySchema.EnsureAsync(originalFactory, options).ConfigureAwait(false);
                        const string key = "stale-takeover";

                        var abandoned = await originalStore.TryClaimAsync(key, "old-fingerprint", CancellationToken.None).ConfigureAwait(false);
                        abandoned.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
                        var expiredTicks = DateTime.UtcNow.Subtract(options.ClaimTimeout).Subtract(TimeSpan.FromMinutes(1)).Ticks;
                        await database.ExecuteNonQueryAsync(
                                $"UPDATE {SqliteIdentifier.Quote(options.TableName)} SET claimed_at = {expiredTicks} WHERE idempotency_key = '{key}';")
                            .ConfigureAwait(false);

                        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        var firstAttempt = Task.Run(async () =>
                        {
                            await start.Task.ConfigureAwait(false);
                            return await firstStore.TryClaimAsync(key, "new-fingerprint", CancellationToken.None).ConfigureAwait(false);
                        });
                        var secondAttempt = Task.Run(async () =>
                        {
                            await start.Task.ConfigureAwait(false);
                            return await secondStore.TryClaimAsync(key, "new-fingerprint", CancellationToken.None).ConfigureAwait(false);
                        });
                        start.SetResult();
                        var takeovers = await Task.WhenAll(firstAttempt, secondAttempt).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);

                        takeovers.Should().ContainSingle(claim => claim.Outcome == IdempotencyClaimOutcome.Granted);
                        takeovers.Should().ContainSingle(claim => claim.Outcome == IdempotencyClaimOutcome.InFlight);
                        var winnerIndex = Array.FindIndex(takeovers, claim => claim.Outcome == IdempotencyClaimOutcome.Granted);
                        var winnerStore = winnerIndex == 0 ? firstStore : secondStore;

                        await originalStore.CompleteAsync(key, abandoned.ClaimToken!, "stale-payload", CancellationToken.None).ConfigureAwait(false);
                        await originalStore.ReleaseAsync(key, abandoned.ClaimToken!, CancellationToken.None).ConfigureAwait(false);
                        await winnerStore.CompleteAsync(key, takeovers[winnerIndex].ClaimToken!, "fresh-payload", CancellationToken.None)
                            .ConfigureAwait(false);

                        var replay = await winnerStore.TryClaimAsync(key, "new-fingerprint", CancellationToken.None).ConfigureAwait(false);
                        replay.Outcome.Should().Be(IdempotencyClaimOutcome.AlreadyCompleted);
                        replay.Payload.Should().Be("fresh-payload");
                        var staleFingerprint = await winnerStore.TryClaimAsync(key, "old-fingerprint", CancellationToken.None).ConfigureAwait(false);
                        staleFingerprint.Outcome.Should().Be(IdempotencyClaimOutcome.FingerprintMismatch);
                    }
                }
            }
        }
    }

    /// <summary>
    ///     Builds a command composition that shares one factory between the unit of work and idempotency store.
    /// </summary>
    /// <param name="factory">The application-owned connection factory.</param>
    /// <param name="options">The idempotency table options.</param>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildProvider(SqliteConnectionFactory factory, SqliteIdempotencyStoreOptions options)
    {
        var services = new ServiceCollection();
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });
            registry.AddCommands(builder =>
            {
                builder.UseSqliteUnitOfWork(factory);
                builder.UseSqliteIdempotencyStore(sqlite =>
                {
                    sqlite.UseConnectionFactory(factory);
                    sqlite.UseOptions(options);
                    sqlite.DisableSchemaInitialization();
                    sqlite.EnableAmbientTransactionProvider();
                });
            });
        });

        return services.BuildServiceProvider();
    }

    /// <summary>
    ///     Inserts the business row inside the active unit-of-work transaction.
    /// </summary>
    /// <param name="unitOfWork">The active unit of work.</param>
    /// <returns>A task that completes after the row is inserted.</returns>
    private static async Task InsertBusinessRowAsync(SqliteUnitOfWork unitOfWork)
    {
        unitOfWork.TryGetCurrent(out var connection, out var transaction).Should().BeTrue();
        using var command = connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO business_rows (id) VALUES (1);";
        await command.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    ///     Counts rows selected by a statement through an independent connection.
    /// </summary>
    /// <param name="database">The temporary database.</param>
    /// <param name="sql">A statement returning one integer count.</param>
    /// <returns>The selected count.</returns>
    private static async Task<long> CountAsync(SqliteTestDatabase database, string sql)
    {
        var result = await database.ExecuteScalarAsync(sql).ConfigureAwait(false);
        return Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Creates retry settings that leave SQLite, rather than an in-process gate, to serialize competing workers.
    /// </summary>
    /// <returns>The pragma settings used by independent worker factories.</returns>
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
}
