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
///     Verifies the completion handler settles only the claim the same mediation was granted: a conflict loser, a
///     denial, and a validation failure release nothing, while an answer after a grant releases the granted key.
/// </summary>
[Collection("Sequential")]
public sealed class IdempotencySettlementTests : LiteBusTestBase
{
    [Fact]
    public async Task A_conflicting_claim_is_never_released_by_the_loser()
    {
        var applications = new ApplicationCounter();
        var store = new ConflictOnReclaimStore();
        var provider = BuildProvider(store, applications, static _ => { });

        // Delivery A holds the claim while B arrives for the same key.
        await store.TryClaimAsync($"{typeof(ApplyPaymentCommand).FullName}:p-9", fingerprint: null).ConfigureAwait(false);

        var mediator = provider.GetRequiredService<ICommandMediator>();

        var first = async () => await mediator
            .SendAsync(new ApplyPaymentCommand { PaymentId = "p-9" }).ConfigureAwait(false);

        await first.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*still being applied*").ConfigureAwait(false);

        // A's claim survived B's failure, so B still conflicts instead of running.
        var second = async () => await mediator
            .SendAsync(new ApplyPaymentCommand { PaymentId = "p-9" }).ConfigureAwait(false);

        await second.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

        applications.Count.Should().Be(0);
        store.ReleaseCalls.Should().BeEmpty();
        store.HeldKeys.Should().Contain($"{typeof(ApplyPaymentCommand).FullName}:p-9");
    }

    [Fact]
    public async Task A_denied_command_never_releases_an_in_flight_claim()
    {
        var applications = new ApplicationCounter();
        var store = new ConflictOnReclaimStore();
        var provider = BuildProvider(
            store,
            applications,
            static builder => { builder.Register<DenyingPaymentGuard>(); });

        await store.TryClaimAsync($"{typeof(ApplyPaymentCommand).FullName}:p-9", fingerprint: null).ConfigureAwait(false);

        var act = async () => await provider.GetRequiredService<ICommandMediator>()
            .SendAsync(new ApplyPaymentCommand { PaymentId = "p-9" }).ConfigureAwait(false);

        // Guards run before the shortcut stage, so the denied mediation never claimed and settles nothing.
        await act.Should().ThrowAsync<LiteBusMessageDeniedException>().ConfigureAwait(false);

        applications.Count.Should().Be(0);
        store.ReleaseCalls.Should().BeEmpty();
        store.HeldKeys.Should().Contain($"{typeof(ApplyPaymentCommand).FullName}:p-9");
    }

    [Fact]
    public async Task An_answered_mediation_releases_the_key_it_claimed()
    {
        var applications = new ApplicationCounter();
        var store = new RecordingGrantStore();
        var provider = BuildProvider(
            store,
            applications,
            static builder => { builder.Register<AnsweringPaymentShortcut>(); });

        await provider.GetRequiredService<ICommandMediator>()
            .SendAsync(new ApplyPaymentCommand { PaymentId = "p-7" }).ConfigureAwait(false);

        // The idempotency shortcut claimed first and a later shortcut answered, so the handler never ran and the
        // granted key is released rather than leaked.
        applications.Count.Should().Be(0);
        store.ClaimCalls.Should().ContainSingle().Which.Should().Be($"{typeof(ApplyPaymentCommand).FullName}:p-7");
        store.ReleaseCalls.Should().ContainSingle().Which.Should().Be($"{typeof(ApplyPaymentCommand).FullName}:p-7");

        // The release carries the token the grant returned, so the store settles exactly the recorded claim.
        store.ReleaseTokens.Should().Equal(store.GrantedTokens);
    }

    [Fact]
    public async Task A_non_success_release_failure_is_logged_and_does_not_crash_an_answered_mediation()
    {
        var applications = new ApplicationCounter();
        var store = new RecordingGrantStore { ThrowOnRelease = true };
        var loggerProvider = new CapturingLoggerProvider();

        var services = new ServiceCollection();
        services.AddSingleton<IIdempotencyStore>(store);
        services.AddSingleton(applications);
        services.AddLogging(logging => logging.AddProvider(loggerProvider));

        using var provider = services
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });

                registry.AddCommands(builder =>
                {
                    builder.Register<ApplyPaymentCommand>();
                    builder.Register<ApplyPaymentCommandHandler>();
                    builder.Register<ApplyPaymentCommandDefinition>();
                    builder.Register<AnsweringPaymentShortcut>();
                    builder.EnableIdempotency();
                });
            })
            .BuildServiceProvider();

        var result = await provider.GetRequiredService<ICommandMediator>()
            .TrySendAsync(new ApplyPaymentCommand { PaymentId = "p-8" }).ConfigureAwait(false);

        result.Outcome.Should().Be(MediationOutcome.Answered);
        applications.Count.Should().Be(0);
        loggerProvider.Entries.Should().ContainSingle(entry =>
            entry.Level == LogLevel.Warning &&
            entry.EventId.Id == 2205 &&
            entry.Message.Contains("p-8", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_non_success_release_failure_preserves_the_handler_exception()
    {
        var applications = new ApplicationCounter();
        var store = new RecordingGrantStore { ThrowOnRelease = true };
        var loggerProvider = new CapturingLoggerProvider();

        var services = new ServiceCollection();
        services.AddSingleton<IIdempotencyStore>(store);
        services.AddSingleton(applications);
        services.AddLogging(logging => logging.AddProvider(loggerProvider));

        using var provider = services
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });

                registry.AddCommands(builder =>
                {
                    builder.Register<ApplyPaymentCommand>();
                    builder.Register<ApplyPaymentCommandHandler>();
                    builder.Register<ApplyPaymentCommandDefinition>();
                    builder.EnableIdempotency();
                });
            })
            .BuildServiceProvider();

        var act = async () => await provider.GetRequiredService<ICommandMediator>()
            .SendAsync(new ApplyPaymentCommand { PaymentId = "p-10", ShouldThrow = true }).ConfigureAwait(false);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("the ledger rejected the payment").ConfigureAwait(false);

        loggerProvider.Entries.Should().ContainSingle(entry =>
            entry.Level == LogLevel.Warning &&
            entry.EventId.Id == 2205 &&
            entry.Message.Contains("p-10", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Builds a provider with idempotency enabled and the given store registered.
    /// </summary>
    /// <param name="store">The store shared with the test.</param>
    /// <param name="applications">The counter recording how many times each handler actually ran.</param>
    /// <param name="configure">Registers the pipeline doubles the test needs.</param>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildProvider(
        IIdempotencyStore store,
        ApplicationCounter applications,
        Action<CommandModuleBuilder> configure)
    {
        var services = new ServiceCollection();
        services.AddSingleton(store);
        services.AddSingleton(applications);

        return services
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });

                registry.AddCommands(builder =>
                {
                    builder.Register<ApplyPaymentCommand>();
                    builder.Register<ApplyPaymentCommandHandler>();
                    builder.Register<ApplyPaymentCommandDefinition>();
                    builder.EnableIdempotency();
                    configure(builder);
                });
            })
            .BuildServiceProvider();
    }

    private sealed class ConflictOnReclaimStore : IIdempotencyStore
    {
        private readonly HashSet<string> _claimed = new(StringComparer.Ordinal);

        public List<string> ReleaseCalls { get; } = [];

        public IReadOnlyCollection<string> HeldKeys => _claimed;

        public Task<IdempotencyClaim> TryClaimAsync(string key, string? fingerprint, CancellationToken cancellationToken = default)
        {
            if (!_claimed.Add(key))
            {
                throw new InvalidOperationException($"the key '{key}' is still being applied");
            }

            return Task.FromResult(IdempotencyClaim.Granted(Guid.NewGuid().ToString("N")));
        }

        public Task CompleteAsync(string key, string claimToken, string? payload, CancellationToken cancellationToken = default)
        {
            _claimed.Remove(key);
            return Task.CompletedTask;
        }

        public Task ReleaseAsync(string key, string claimToken, CancellationToken cancellationToken = default)
        {
            ReleaseCalls.Add(key);
            _claimed.Remove(key);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingGrantStore : IIdempotencyStore
    {
        public bool ThrowOnRelease { get; set; }

        public List<string> ClaimCalls { get; } = [];

        public List<string> GrantedTokens { get; } = [];

        public List<string> ReleaseCalls { get; } = [];

        public List<string> ReleaseTokens { get; } = [];

        public Task<IdempotencyClaim> TryClaimAsync(string key, string? fingerprint, CancellationToken cancellationToken = default)
        {
            ClaimCalls.Add(key);

            var granted = Guid.NewGuid().ToString("N");
            GrantedTokens.Add(granted);

            return Task.FromResult(IdempotencyClaim.Granted(granted));
        }

        public Task CompleteAsync(string key, string claimToken, string? payload, CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        public Task ReleaseAsync(string key, string claimToken, CancellationToken cancellationToken = default)
        {
            ReleaseCalls.Add(key);
            ReleaseTokens.Add(claimToken);

            if (ThrowOnRelease)
            {
                throw new TimeoutException("store release timed out");
            }

            return Task.CompletedTask;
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

    private sealed class DenyingPaymentGuard : ICommandGuard<ApplyPaymentCommand>
    {
        public Task<Verdict> DecideAsync(ApplyPaymentCommand message, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(message);

            return Task.FromResult(Verdict.Deny("the test double denies every payment"));
        }
    }

    [HandlerPriority(10)]
    private sealed class AnsweringPaymentShortcut : ICommandShortcut<ApplyPaymentCommand>
    {
        public Task<Shortcut> TryAnswerAsync(ApplyPaymentCommand message, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(message);

            return Task.FromResult(Shortcut.Answer("answered after the idempotency shortcut claimed"));
        }
    }
}
