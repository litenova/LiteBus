using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LiteBus.Mediator.UnitTests.Idempotency;

/// <summary>
///     Verifies releasing an idempotency claim on <see cref="MediationOutcome.Succeeded" /> via
///     <see cref="KeyedIdempotencyDeclaration.ReleaseClaimWhen{TResult}" /> and
///     <see cref="IdempotencyExecutionContextExtensions.ReleaseIdempotencyClaim" /> across single and batched
///     commands, with and without unit-of-work / separately-committed stores.
/// </summary>
[Collection("Sequential")]
public sealed class IdempotencyReleaseOnSuccessTests : LiteBusTestBase
{
    [Fact]
    public async Task ReleaseClaimWhen_releases_transient_result_and_skips_serialization_so_retry_runs_again()
    {
        var store = new SpyIdempotencyStore();
        var serializer = new SpyMessageSerializer();
        var counter = new ChargeAttemptCounter();

        using var provider = BuildSingleProvider(store, serializer, counter);
        var mediator = provider.GetRequiredService<ICommandMediator>();

        var first = await mediator
            .TrySendAsync(new ChargeGatewayCommand { ChargeId = "c-1", SimulateTimeout = true })
            .ConfigureAwait(false);

        first.Outcome.Should().Be(MediationOutcome.Succeeded);
        first.Value.Should().NotBeNull();
        first.Value!.OutcomeUnknown.Should().BeTrue();
        counter.Attempts.Should().Be(1);
        store.ReleaseCalls.Should().ContainSingle();
        store.CompleteCalls.Should().BeEmpty();
        serializer.SerializeCount.Should().Be(0);

        var second = await mediator
            .TrySendAsync(new ChargeGatewayCommand { ChargeId = "c-1", SimulateTimeout = false })
            .ConfigureAwait(false);

        second.Outcome.Should().Be(MediationOutcome.Succeeded);
        second.Value!.OutcomeUnknown.Should().BeFalse();
        second.Value.Reference.Should().Be("charged-c-1-attempt-2");
        counter.Attempts.Should().Be(2);
        store.CompleteCalls.Should().ContainSingle();
        serializer.SerializeCount.Should().Be(1);

        var third = await mediator
            .TrySendAsync(new ChargeGatewayCommand { ChargeId = "c-1", SimulateTimeout = false })
            .ConfigureAwait(false);

        third.Outcome.Should().Be(MediationOutcome.Answered);
        third.Value!.Reference.Should().Be("charged-c-1-attempt-2");
        counter.Attempts.Should().Be(2);
    }

    [Fact]
    public async Task ReleaseClaimWhen_predicate_throwing_releases_claim_and_rethrows()
    {
        var store = new SpyIdempotencyStore();
        var serializer = new SpyMessageSerializer();
        var counter = new ChargeAttemptCounter();

        using var provider = BuildSingleProvider(store, serializer, counter);
        var mediator = provider.GetRequiredService<ICommandMediator>();

        var act = async () => await mediator
            .SendAsync(new ThrowingPredicateCommand { ChargeId = "c-throw" })
            .ConfigureAwait(false);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("predicate boom").ConfigureAwait(false);

        store.ReleaseCalls.Should().ContainSingle();
        store.CompleteCalls.Should().BeEmpty();
        serializer.SerializeCount.Should().Be(0);
    }

    [Fact]
    public async Task ReleaseIdempotencyClaim_commits_unit_of_work_and_releases_claim_so_retry_runs_again()
    {
        var store = new SpyIdempotencyStore();
        var events = new List<string>();
        var counter = new ChargeAttemptCounter();

        using var provider = BuildUnitOfWorkProvider(store, events, counter);
        var mediator = provider.GetRequiredService<ICommandMediator>();

        var first = await mediator
            .TrySendAsync(new ImperativeReleaseCommand { ChargeId = "imp-1", ShouldRelease = true })
            .ConfigureAwait(false);

        first.Outcome.Should().Be(MediationOutcome.Succeeded);
        first.Value!.OutcomeUnknown.Should().BeTrue();
        counter.Attempts.Should().Be(1);
        events.Should().Contain("uow:commit");
        store.CompleteCalls.Should().BeEmpty();
        store.ReleaseCalls.Should().ContainSingle();

        var second = await mediator
            .TrySendAsync(new ImperativeReleaseCommand { ChargeId = "imp-1", ShouldRelease = false })
            .ConfigureAwait(false);

        second.Outcome.Should().Be(MediationOutcome.Succeeded);
        second.Value!.OutcomeUnknown.Should().BeFalse();
        counter.Attempts.Should().Be(2);
        store.CompleteCalls.Should().ContainSingle();
    }

    [Fact]
    public async Task ReleaseIdempotencyClaim_without_active_claim_is_a_safe_noop()
    {
        var store = new SpyIdempotencyStore();
        var events = new List<string>();
        var counter = new ChargeAttemptCounter();

        using var provider = BuildUnitOfWorkProvider(store, events, counter);
        var mediator = provider.GetRequiredService<ICommandMediator>();

        var result = await mediator
            .TrySendAsync(new UnkeyedImperativeReleaseCommand())
            .ConfigureAwait(false);

        result.Outcome.Should().Be(MediationOutcome.Succeeded);
        events.Should().Contain("uow:commit");
        store.CompleteCalls.Should().BeEmpty();
        store.ReleaseCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task SeparatelyCommittedStore_with_unit_of_work_commits_before_releasing_and_retries_transient_release_failure()
    {
        var events = new List<string>();
        var store = new SpySeparatelyCommittedStore(events) { ReleaseFailuresBeforeSuccess = 2 };
        var counter = new ChargeAttemptCounter();

        using var provider = BuildUnitOfWorkProvider(store, events, counter);
        var mediator = provider.GetRequiredService<ICommandMediator>();

        var result = await mediator
            .TrySendAsync(new ChargeGatewayCommand { ChargeId = "sep-1", SimulateTimeout = true })
            .ConfigureAwait(false);

        result.Outcome.Should().Be(MediationOutcome.Succeeded);
        result.Value!.OutcomeUnknown.Should().BeTrue();
        store.ReleaseAttempts.Should().Be(3);
        store.CompleteCalls.Should().BeEmpty();

        events.Should().Equal(
            "store:claim",
            "uow:commit",
            "store:release-fail",
            "store:release-fail",
            "store:release-ok");
    }

    [Fact]
    public async Task SeparatelyCommittedStore_with_unit_of_work_logs_when_post_commit_release_retries_exhaust_without_failing_mediation()
    {
        var events = new List<string>();
        var store = new SpySeparatelyCommittedStore(events) { ReleaseFailuresBeforeSuccess = 10 };
        var counter = new ChargeAttemptCounter();
        var loggerProvider = new CapturingLoggerProvider();

        using var provider = BuildUnitOfWorkProvider(store, events, counter, loggerProvider);
        var mediator = provider.GetRequiredService<ICommandMediator>();

        var result = await mediator
            .TrySendAsync(new ChargeGatewayCommand { ChargeId = "sep-exhaust", SimulateTimeout = true })
            .ConfigureAwait(false);

        result.Outcome.Should().Be(MediationOutcome.Succeeded);
        store.ReleaseAttempts.Should().Be(4);
        loggerProvider.Entries.Should().ContainSingle(entry =>
            entry.Level == LogLevel.Warning &&
            entry.EventId.Id == 2206 &&
            entry.Message.Contains("sep-exhaust", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SeparatelyCommittedStore_releases_deferred_release_claim_when_commit_throws()
    {
        var events = new List<string>();
        var store = new SpySeparatelyCommittedStore(events);
        var counter = new ChargeAttemptCounter();

        using var provider = BuildUnitOfWorkProvider(store, events, counter, commitThrows: true);
        var mediator = provider.GetRequiredService<ICommandMediator>();

        var act = async () => await mediator
            .SendAsync(new ChargeGatewayCommand { ChargeId = "sep-commit-fail", SimulateTimeout = true })
            .ConfigureAwait(false);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("commit failed").ConfigureAwait(false);

        store.ReleaseAttempts.Should().Be(1);
        events.Should().Equal(
            "store:claim",
            "uow:commit-fail",
            "store:release-ok");
    }

    [Fact]
    public async Task CommandBatch_with_unmarked_store_releases_transient_command_and_completes_other_before_commit()
    {
        var events = new List<string>();
        var store = new SpyIdempotencyStore(events);
        var serializer = new SpyMessageSerializer();
        var counter = new ChargeAttemptCounter();

        using var provider = BuildUnitOfWorkProvider(store, events, counter, serializer: serializer);
        var batchMediator = provider.GetRequiredService<ICommandBatchMediator>();
        var commandMediator = provider.GetRequiredService<ICommandMediator>();

        var batch = await batchMediator.TrySendManyAsync(
        [
            new ChargeGatewayCommand { ChargeId = "b-1", SimulateTimeout = true },
            new ChargeGatewayCommand { ChargeId = "b-2", SimulateTimeout = false }
        ]).ConfigureAwait(false);

        batch.Outcome.Should().Be(CommandBatchOutcome.Committed);
        store.ReleaseCalls.Should().ContainSingle(key => key.Contains("b-1", StringComparison.Ordinal));
        store.CompleteCalls.Should().ContainSingle(key => key.Contains("b-2", StringComparison.Ordinal));
        serializer.SerializeCount.Should().Be(1);

        events.Should().Equal(
            "store:claim",
            "store:claim",
            "store:release-ok",
            "store:complete-ok",
            "uow:commit");

        // Retrying the transient command executes it again, while the committed one replays.
        var retryTransient = await commandMediator
            .TrySendAsync(new ChargeGatewayCommand { ChargeId = "b-1", SimulateTimeout = false })
            .ConfigureAwait(false);
        var retryCompleted = await commandMediator
            .TrySendAsync(new ChargeGatewayCommand { ChargeId = "b-2", SimulateTimeout = false })
            .ConfigureAwait(false);

        retryTransient.Outcome.Should().Be(MediationOutcome.Succeeded);
        retryCompleted.Outcome.Should().Be(MediationOutcome.Answered);
        counter.Attempts.Should().Be(3);
    }

    [Fact]
    public async Task CommandBatch_with_separately_committed_store_commits_then_retries_post_commit_release()
    {
        var events = new List<string>();
        var store = new SpySeparatelyCommittedStore(events) { ReleaseFailuresBeforeSuccess = 2 };
        var counter = new ChargeAttemptCounter();

        using var provider = BuildUnitOfWorkProvider(store, events, counter);
        var batchMediator = provider.GetRequiredService<ICommandBatchMediator>();

        var batch = await batchMediator.TrySendManyAsync(
        [
            new ImperativeReleaseCommand { ChargeId = "sb-1", ShouldRelease = true },
            new ChargeGatewayCommand { ChargeId = "sb-2", SimulateTimeout = false }
        ]).ConfigureAwait(false);

        batch.Outcome.Should().Be(CommandBatchOutcome.Committed);
        store.ReleaseAttempts.Should().Be(3);
        store.CompleteCalls.Should().ContainSingle(key => key.Contains("sb-2", StringComparison.Ordinal));

        events.Should().Equal(
            "store:claim",
            "store:claim",
            "uow:commit",
            "store:release-fail",
            "store:release-fail",
            "store:release-ok",
            "store:complete-ok");
    }

    [Fact]
    public async Task CommandBatch_with_separately_committed_store_logs_when_post_commit_release_retries_exhaust()
    {
        var events = new List<string>();
        var store = new SpySeparatelyCommittedStore(events) { ReleaseFailuresBeforeSuccess = 10 };
        var counter = new ChargeAttemptCounter();
        var loggerProvider = new CapturingLoggerProvider();

        using var provider = BuildUnitOfWorkProvider(store, events, counter, loggerProvider);
        var batchMediator = provider.GetRequiredService<ICommandBatchMediator>();

        var batch = await batchMediator.TrySendManyAsync(
        [
            new ChargeGatewayCommand { ChargeId = "sb-exhaust", SimulateTimeout = true }
        ]).ConfigureAwait(false);

        batch.Outcome.Should().Be(CommandBatchOutcome.Committed);
        store.ReleaseAttempts.Should().Be(4);
        loggerProvider.Entries.Should().ContainSingle(entry =>
            entry.Level == LogLevel.Warning &&
            entry.EventId.Id == 2204 &&
            entry.Message.Contains("sb-exhaust", StringComparison.Ordinal));
    }

    private static ServiceProvider BuildSingleProvider(
        IIdempotencyStore store,
        IMessageSerializer serializer,
        ChargeAttemptCounter counter)
    {
        var services = new ServiceCollection();
        services.AddSingleton(store);
        services.AddSingleton(serializer);
        services.AddSingleton(counter);

        return services
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddCommands(builder =>
                {
                    RegisterReleaseTestTypes(builder);
                    builder.EnableIdempotency();
                });
            })
            .BuildServiceProvider();
    }

    private static ServiceProvider BuildUnitOfWorkProvider(
        IIdempotencyStore store,
        List<string> events,
        ChargeAttemptCounter counter,
        CapturingLoggerProvider? loggerProvider = null,
        IMessageSerializer? serializer = null,
        bool commitThrows = false)
    {
        var services = new ServiceCollection();
        services.AddSingleton(store);
        services.AddSingleton(events);
        services.AddSingleton(counter);
        services.AddSingleton(new UnitOfWorkConfig(commitThrows));

        if (serializer is not null)
        {
            services.AddSingleton(serializer);
        }

        if (loggerProvider is not null)
        {
            services.AddLogging(logging => logging.AddProvider(loggerProvider));
        }

        return services
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddCommands(builder =>
                {
                    RegisterReleaseTestTypes(builder);
                    builder.UseUnitOfWork<RecordingUnitOfWork>();
                    builder.EnableIdempotency();
                });
            })
            .BuildServiceProvider();
    }

    private static void RegisterReleaseTestTypes(CommandModuleBuilder builder)
    {
        builder.Register<ChargeGatewayCommand>();
        builder.Register<ChargeGatewayCommandHandler>();
        builder.Register<ChargeGatewayCommandDefinition>();
        builder.Register<ThrowingPredicateCommand>();
        builder.Register<ThrowingPredicateCommandHandler>();
        builder.Register<ThrowingPredicateCommandDefinition>();
        builder.Register<ImperativeReleaseCommand>();
        builder.Register<ImperativeReleaseCommandHandler>();
        builder.Register<ImperativeReleaseCommandDefinition>();
        builder.Register<UnkeyedImperativeReleaseCommand>();
        builder.Register<UnkeyedImperativeReleaseCommandHandler>();
    }

    private sealed class ChargeAttemptCounter
    {
        public int Attempts { get; set; }
    }

    private sealed record UnitOfWorkConfig(bool CommitThrows);

    private sealed record ChargeOutcome(bool OutcomeUnknown, string Reference);

    private sealed class ChargeGatewayCommand : ICommand<ChargeOutcome>
    {
        public string ChargeId { get; init; } = string.Empty;

        public bool SimulateTimeout { get; init; }
    }

    private sealed class ChargeGatewayCommandDefinition : IIdempotencyDefinition<ChargeGatewayCommand>
    {
        public IdempotencyDeclaration Idempotency =>
            IdempotencyDeclaration.KeyedBy<ChargeGatewayCommand>(command => command.ChargeId)
                .ReleaseClaimWhen<ChargeOutcome>(outcome => outcome.OutcomeUnknown)
                with
            { ReplayResult = true };
    }

    private sealed class ChargeGatewayCommandHandler : ICommandHandler<ChargeGatewayCommand, ChargeOutcome>
    {
        private readonly ChargeAttemptCounter _counter;

        public ChargeGatewayCommandHandler(ChargeAttemptCounter counter)
        {
            _counter = counter;
        }

        public Task<ChargeOutcome> HandleAsync(ChargeGatewayCommand message, CancellationToken cancellationToken = default)
        {
            _counter.Attempts++;
            return Task.FromResult(new ChargeOutcome(
                message.SimulateTimeout,
                $"charged-{message.ChargeId}-attempt-{_counter.Attempts}"));
        }
    }

    private sealed class ThrowingPredicateCommand : ICommand<ChargeOutcome>
    {
        public string ChargeId { get; init; } = string.Empty;
    }

    private sealed class ThrowingPredicateCommandDefinition : IIdempotencyDefinition<ThrowingPredicateCommand>
    {
        public IdempotencyDeclaration Idempotency =>
            IdempotencyDeclaration.KeyedBy<ThrowingPredicateCommand>(command => command.ChargeId)
                .ReleaseClaimWhen<ChargeOutcome>(_ => throw new InvalidOperationException("predicate boom"))
                with
            { ReplayResult = true };
    }

    private sealed class ThrowingPredicateCommandHandler : ICommandHandler<ThrowingPredicateCommand, ChargeOutcome>
    {
        public Task<ChargeOutcome> HandleAsync(ThrowingPredicateCommand message, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new ChargeOutcome(false, message.ChargeId));
        }
    }

    private sealed class ImperativeReleaseCommand : ICommand<ChargeOutcome>
    {
        public string ChargeId { get; init; } = string.Empty;

        public bool ShouldRelease { get; init; }
    }

    private sealed class ImperativeReleaseCommandDefinition : IIdempotencyDefinition<ImperativeReleaseCommand>
    {
        public IdempotencyDeclaration Idempotency =>
            IdempotencyDeclaration.KeyedBy<ImperativeReleaseCommand>(command => command.ChargeId)
                with
            { ReplayResult = true };
    }

    private sealed class ImperativeReleaseCommandHandler : ICommandHandler<ImperativeReleaseCommand, ChargeOutcome>
    {
        private readonly ChargeAttemptCounter _counter;

        private readonly IExecutionContext _executionContext;

        public ImperativeReleaseCommandHandler(ChargeAttemptCounter counter, IExecutionContext executionContext)
        {
            _counter = counter;
            _executionContext = executionContext;
        }

        public Task<ChargeOutcome> HandleAsync(ImperativeReleaseCommand message, CancellationToken cancellationToken = default)
        {
            _counter.Attempts++;

            if (message.ShouldRelease)
            {
                _executionContext.ReleaseIdempotencyClaim();
            }

            return Task.FromResult(new ChargeOutcome(
                message.ShouldRelease,
                $"imperative-{message.ChargeId}-attempt-{_counter.Attempts}"));
        }
    }

    private sealed class UnkeyedImperativeReleaseCommand : ICommand<string>;

    private sealed class UnkeyedImperativeReleaseCommandHandler : ICommandHandler<UnkeyedImperativeReleaseCommand, string>
    {
        private readonly IExecutionContext _executionContext;

        public UnkeyedImperativeReleaseCommandHandler(IExecutionContext executionContext)
        {
            _executionContext = executionContext;
        }

        public Task<string> HandleAsync(UnkeyedImperativeReleaseCommand message, CancellationToken cancellationToken = default)
        {
            _executionContext.ReleaseIdempotencyClaim();
            return Task.FromResult("ok");
        }
    }

    private sealed class RecordingUnitOfWork : IUnitOfWork
    {
        private readonly UnitOfWorkConfig _config;

        private readonly List<string> _events;

        public RecordingUnitOfWork(List<string> events, UnitOfWorkConfig config)
        {
            _events = events;
            _config = config;
        }

        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            if (_config.CommitThrows)
            {
                _events.Add("uow:commit-fail");
                throw new InvalidOperationException("commit failed");
            }

            _events.Add("uow:commit");
            return Task.CompletedTask;
        }
    }

    private class SpyIdempotencyStore : IIdempotencyStore
    {
        private readonly Dictionary<string, (string Token, string? Payload, bool Completed)> _entries = new(StringComparer.Ordinal);

        private readonly List<string>? _events;

        public SpyIdempotencyStore(List<string>? events = null)
        {
            _events = events;
        }

        public int ReleaseAttempts { get; protected set; }

        public int ReleaseFailuresBeforeSuccess { get; init; }

        public List<string> ReleaseCalls { get; } = [];

        public List<string> CompleteCalls { get; } = [];

        public Task<IdempotencyClaim> TryClaimAsync(string key, string? fingerprint, CancellationToken cancellationToken = default)
        {
            _events?.Add("store:claim");

            if (_entries.TryGetValue(key, out var existing))
            {
                return Task.FromResult(existing.Completed
                    ? IdempotencyClaim.AlreadyCompleted(existing.Payload)
                    : IdempotencyClaim.InFlight);
            }

            var token = Guid.NewGuid().ToString("N");
            _entries[key] = (token, null, false);
            return Task.FromResult(IdempotencyClaim.Granted(token));
        }

        public Task CompleteAsync(string key, string claimToken, string? payload, CancellationToken cancellationToken = default)
        {
            CompleteCalls.Add(key);
            _events?.Add("store:complete-ok");

            if (_entries.TryGetValue(key, out var existing) && existing.Token == claimToken)
            {
                _entries[key] = (claimToken, payload, true);
            }

            return Task.CompletedTask;
        }

        public Task ReleaseAsync(string key, string claimToken, CancellationToken cancellationToken = default)
        {
            ReleaseAttempts++;

            if (ReleaseAttempts <= ReleaseFailuresBeforeSuccess)
            {
                _events?.Add("store:release-fail");
                throw new TimeoutException("transient store failure");
            }

            ReleaseCalls.Add(key);
            _events?.Add("store:release-ok");

            if (_entries.TryGetValue(key, out var existing) && existing.Token == claimToken)
            {
                _entries.Remove(key);
            }

            return Task.CompletedTask;
        }
    }

    private sealed class SpySeparatelyCommittedStore : SpyIdempotencyStore, ISeparatelyCommittedIdempotencyStore
    {
        public SpySeparatelyCommittedStore(List<string> events)
            : base(events)
        {
        }
    }

    private sealed class SpyMessageSerializer : IMessageSerializer
    {
        private readonly SystemTextJsonMessageSerializer _inner = new();

        public int SerializeCount { get; private set; }

        public Task<string> SerializeAsync<TMessage>(TMessage message, CancellationToken cancellationToken = default)
            where TMessage : notnull
        {
            SerializeCount++;
            return _inner.SerializeAsync(message, cancellationToken);
        }

        public Task<object> DeserializeAsync(Type messageType, string payload, CancellationToken cancellationToken = default)
        {
            return _inner.DeserializeAsync(messageType, payload, cancellationToken);
        }
    }

    private sealed record CapturedLogEntry(LogLevel Level, EventId EventId, string Message, Exception? Exception);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public List<CapturedLogEntry> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName)
        {
            return new CapturingLogger(Entries);
        }

        public void Dispose()
        {
        }

        private sealed class CapturingLogger : ILogger
        {
            private readonly List<CapturedLogEntry> _entries;

            public CapturingLogger(List<CapturedLogEntry> entries)
            {
                _entries = entries;
            }

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                _entries.Add(new CapturedLogEntry(logLevel, eventId, formatter(state, exception), exception));
            }
        }
    }
}
