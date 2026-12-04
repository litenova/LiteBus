using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Commands.Storage.Sqlite;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Extensions.Microsoft.DependencyInjection;
using LiteBus.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Commands;

/// <summary>
///     Verifies mediated command idempotency with <see cref="SqliteUnitOfWork" /> and
///     <see cref="SqliteTransactionalWriteMode.AllowImmediateCommit" /> across commit, replay, and rollback-release retry paths.
/// </summary>
public sealed class SqliteMediatedIdempotencyTests
{
    /// <summary>
    ///     Verifies that a mediated idempotent command commits alongside <see cref="SqliteUnitOfWork" /> and replays its cached result on repeat.
    /// </summary>
    /// <returns>A task that completes when both initial execution and cached replay assertions succeed.</returns>
    [Fact]
    public async Task SendAsync_WithAllowImmediateCommit_ShouldCommitAndReplay()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                await SqliteIdempotencySchema.EnsureAsync(factory).ConfigureAwait(false);
                var state = new HandlerExecutionState();
                var provider = BuildProvider(factory, state);
                await using (provider.ConfigureAwait(false))
                {
                    using var firstScope = provider.CreateScope();
                    var firstCommands = firstScope.ServiceProvider.GetRequiredService<ICommandMediator>();
                    var first = await firstCommands
                        .SendAsync(new MediatedIdempotentCommand("key-commit-replay"))
                        .WaitAsync(TimeSpan.FromSeconds(5))
                        .ConfigureAwait(false);

                    using var replayScope = provider.CreateScope();
                    var replayCommands = replayScope.ServiceProvider.GetRequiredService<ICommandMediator>();
                    var second = await replayCommands
                        .SendAsync(new MediatedIdempotentCommand("key-commit-replay"))
                        .WaitAsync(TimeSpan.FromSeconds(5))
                        .ConfigureAwait(false);

                    first.Should().Be("handled:key-commit-replay:1");
                    second.Should().Be("handled:key-commit-replay:1");
                    state.Runs.Should().Be(1);
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that when a mediated idempotent command throws, the active <see cref="SqliteUnitOfWork" /> rolls back,
    ///     releases the idempotency claim after completion without deadlocking, and allows a retry with the same key to succeed.
    /// </summary>
    /// <returns>A task that completes when both failure release and retry execution succeed.</returns>
    [Fact]
    public async Task SendAsync_WhenHandlerThrowsWithAllowImmediateCommit_ShouldReleaseClaimAfterRollbackAndAllowRetry()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                await SqliteIdempotencySchema.EnsureAsync(factory).ConfigureAwait(false);
                var state = new HandlerExecutionState { FailNextAttempt = true };
                var provider = BuildProvider(factory, state);
                await using (provider.ConfigureAwait(false))
                {
                    using (var failingScope = provider.CreateScope())
                    {
                        var commands = failingScope.ServiceProvider.GetRequiredService<ICommandMediator>();
                        var act = () => commands
                            .SendAsync(new MediatedIdempotentCommand("key-throw-retry"))
                            .WaitAsync(TimeSpan.FromSeconds(5));
                        await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
                    }

                    state.FailNextAttempt = false;

                    using (var retryScope = provider.CreateScope())
                    {
                        var commands = retryScope.ServiceProvider.GetRequiredService<ICommandMediator>();
                        var result = await commands
                            .SendAsync(new MediatedIdempotentCommand("key-throw-retry"))
                            .WaitAsync(TimeSpan.FromSeconds(5))
                            .ConfigureAwait(false);
                        result.Should().Be("handled:key-throw-retry:2");
                    }

                    state.Runs.Should().Be(2);
                }
            }
        }
    }

    /// <summary>
    ///     Builds a service provider with mediated SQLite unit of work and ambient-transactional idempotency in immediate-commit claim mode.
    /// </summary>
    private static ServiceProvider BuildProvider(SqliteConnectionFactory factory, HandlerExecutionState state)
    {
        var services = new ServiceCollection();
        services.AddSingleton(factory);
        services.AddSingleton(state);
        services.AddLiteBus(liteBus =>
        {
            liteBus.AddMessaging(_ => { });
            liteBus.AddCommands(commands =>
            {
                commands.Register<MediatedIdempotentCommand>();
                commands.Register<MediatedIdempotentCommandHandler>();
                commands.Register<MediatedIdempotentCommandDefinition>();
                commands.UseUnitOfWork<SqliteUnitOfWork>();
                commands.EnableIdempotency();
                commands.UseSqliteIdempotencyStore(sqlite =>
                {
                    sqlite.UseConnectionFactory(factory);
                    sqlite.EnableAmbientTransactionProvider(SqliteTransactionalWriteMode.AllowImmediateCommit);
                    sqlite.DisableSchemaInitialization();
                });
            });
        });
        services.AddScoped<SqliteUnitOfWork>(static sp =>
            new SqliteUnitOfWork(sp.GetRequiredService<SqliteConnectionFactory>(), sp));
        services.AddScoped<ISqliteTransactionProvider>(static sp =>
            sp.GetRequiredService<SqliteUnitOfWork>());
        return services.BuildServiceProvider();
    }

    /// <summary>
    ///     Tracks execution counts and simulated handler failure behavior across test runs.
    /// </summary>
    private sealed class HandlerExecutionState
    {
        /// <summary>
        ///     The number of times the test handler has been invoked.
        /// </summary>
        private int _runs;

        /// <summary>
        ///     Gets the number of times the handler has run.
        /// </summary>
        public int Runs => Volatile.Read(ref _runs);

        /// <summary>
        ///     Gets or sets a value indicating whether the next handler invocation should throw.
        /// </summary>
        public bool FailNextAttempt { get; set; }

        /// <summary>
        ///     Increments and returns the invocation count.
        /// </summary>
        public int NextRun()
        {
            return Interlocked.Increment(ref _runs);
        }
    }

    /// <summary>
    ///     Test command declaring keyed idempotency with result replay.
    /// </summary>
    private sealed record MediatedIdempotentCommand(string Key) : ICommand<string>;

    /// <summary>
    ///     Handles <see cref="MediatedIdempotentCommand" />.
    /// </summary>
    private sealed class MediatedIdempotentCommandHandler : ICommandHandler<MediatedIdempotentCommand, string>
    {
        /// <summary>
        ///     Shared execution counter and failure switch.
        /// </summary>
        private readonly HandlerExecutionState _state;

        /// <summary>
        ///     Initializes a new instance of the <see cref="MediatedIdempotentCommandHandler" /> class.
        /// </summary>
        /// <param name="state">The shared execution state.</param>
        public MediatedIdempotentCommandHandler(HandlerExecutionState state)
        {
            _state = state;
        }

        /// <inheritdoc />
        public Task<string> HandleAsync(MediatedIdempotentCommand message, CancellationToken cancellationToken = default)
        {
            var run = _state.NextRun();
            if (_state.FailNextAttempt)
            {
                throw new InvalidOperationException("Simulated handler failure.");
            }

            return Task.FromResult($"handled:{message.Key}:{run}");
        }
    }

    /// <summary>
    ///     Idempotency definition for <see cref="MediatedIdempotentCommand" />.
    /// </summary>
    private sealed class MediatedIdempotentCommandDefinition : IIdempotencyDefinition<MediatedIdempotentCommand>
    {
        /// <inheritdoc />
        public IdempotencyDeclaration Idempotency =>
            IdempotencyDeclaration.KeyedBy<MediatedIdempotentCommand>(command => command.Key) with { ReplayResult = true };
    }
}
