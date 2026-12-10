using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Commands.Recurring;
using System.Runtime.CompilerServices;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Mediator.UnitTests.Tenancy;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace LiteBus.Mediator.UnitTests.UseCases.Commands;

/// <summary>
///     Verifies deterministic recurring passes against a manually advanced clock, without background timers.
/// </summary>
public sealed class RecurringCommandRunnerTests
{
    [Fact]
    public async Task RunDueOnceAsync_sends_each_due_interval_command_once()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 5, 8, 0, 0, TimeSpan.Zero));
        var log = new SendLog();
        var services = new ServiceCollection();
        services.AddSingleton(log);
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(messaging => messaging.UseTimeProvider(clock));
            registry.AddCommands(commands => commands
                .Register<HourlyCommandHandler>()
                .AddRecurring(() => new HourlyCommand(), host => host.Interval = TimeSpan.FromHours(1))
                .Register<TwoHourlyCommandHandler>()
                .AddRecurring(() => new TwoHourlyCommand(), host => host.Interval = TimeSpan.FromHours(2)));
        });
        var provider = services.BuildServiceProvider();
        await using var disposeProvider = provider.ConfigureAwait(false);
        var runner = provider.GetRequiredService<IRecurringCommandRunner>();

        await runner.RunDueOnceAsync().ConfigureAwait(false);
        await runner.RunDueOnceAsync().ConfigureAwait(false);

        log.CountOf<HourlyCommand>().Should().Be(1);
        log.CountOf<TwoHourlyCommand>().Should().Be(1);

        clock.Advance(TimeSpan.FromHours(1));
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        await runner.RunDueOnceAsync().ConfigureAwait(false);

        log.CountOf<HourlyCommand>().Should().Be(2);
        log.CountOf<TwoHourlyCommand>().Should().Be(1);
    }

    [Fact]
    public async Task RunDueOnceAsync_never_sends_a_scheduled_command_before_its_occurrence()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 5, 8, 0, 0, TimeSpan.Zero));
        var log = new SendLog();
        var services = new ServiceCollection();
        services.AddSingleton(log);
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(messaging => messaging.UseTimeProvider(clock));
            registry.AddCommands(commands => commands
                .Register<ScheduledCommandHandler>()
                .AddRecurring(
                    () => new ScheduledCommand(),
                    host => host.Schedule = RecurringSchedules.DailyAt(new TimeOnly(9, 0))));
        });
        var provider = services.BuildServiceProvider();
        await using var disposeProvider = provider.ConfigureAwait(false);
        var runner = provider.GetRequiredService<IRecurringCommandRunner>();

        await runner.RunDueOnceAsync().ConfigureAwait(false);
        clock.Advance(TimeSpan.FromMinutes(59));
        await runner.RunDueOnceAsync().ConfigureAwait(false);

        log.CountOf<ScheduledCommand>().Should().Be(0);

        clock.Advance(TimeSpan.FromMinutes(1));
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        await runner.RunDueOnceAsync().ConfigureAwait(false);

        log.CountOf<ScheduledCommand>().Should().Be(1);
    }

    [Fact]
    public async Task RunDueOnceAsync_runs_remaining_registrations_when_one_fails_and_rethrows_the_failure()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 5, 8, 0, 0, TimeSpan.Zero));
        var log = new SendLog();
        var services = new ServiceCollection();
        services.AddSingleton(log);
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(messaging => messaging.UseTimeProvider(clock));
            registry.AddCommands(commands => commands
                .Register<FailingCommandHandler>()
                .AddRecurring(() => new FailingCommand(), host => host.Interval = TimeSpan.FromHours(1))
                .Register<AfterFailureCommandHandler>()
                .AddRecurring(() => new AfterFailureCommand(), host => host.Interval = TimeSpan.FromHours(1)));
        });
        var provider = services.BuildServiceProvider();
        await using var disposeProvider = provider.ConfigureAwait(false);
        var runner = provider.GetRequiredService<IRecurringCommandRunner>();

        var act = () => runner.RunDueOnceAsync();
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("first registration failed").ConfigureAwait(false);

        // The broken first registration did not starve the one after it.
        log.CountOf<FailingCommand>().Should().Be(1);
        log.CountOf<AfterFailureCommand>().Should().Be(1);

        // The failed registration stayed due and fails again; the healthy one already advanced.
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("first registration failed").ConfigureAwait(false);

        log.CountOf<FailingCommand>().Should().Be(2);
        log.CountOf<AfterFailureCommand>().Should().Be(1);
    }

    [Fact]
    public async Task RunDueOnceAsync_aggregates_several_failures_after_running_the_rest()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 5, 8, 0, 0, TimeSpan.Zero));
        var log = new SendLog();
        var services = new ServiceCollection();
        services.AddSingleton(log);
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(messaging => messaging.UseTimeProvider(clock));
            registry.AddCommands(commands => commands
                .Register<FailingCommandHandler>()
                .AddRecurring(() => new FailingCommand(), host => host.Interval = TimeSpan.FromHours(1))
                .Register<SecondFailingCommandHandler>()
                .AddRecurring(() => new SecondFailingCommand(), host => host.Interval = TimeSpan.FromHours(1))
                .Register<AfterFailureCommandHandler>()
                .AddRecurring(() => new AfterFailureCommand(), host => host.Interval = TimeSpan.FromHours(1)));
        });
        var provider = services.BuildServiceProvider();
        await using var disposeProvider = provider.ConfigureAwait(false);
        var runner = provider.GetRequiredService<IRecurringCommandRunner>();

        var act = () => runner.RunDueOnceAsync();
        var thrown = await act.Should().ThrowAsync<AggregateException>().ConfigureAwait(false);

        thrown.Which.InnerExceptions.Should().HaveCount(2);
        thrown.Which.InnerExceptions[0].Message.Should().Be("first registration failed");
        thrown.Which.InnerExceptions[1].Message.Should().Be("second registration failed");
        log.CountOf<AfterFailureCommand>().Should().Be(1);
    }

    [Fact]
    public async Task RunDueOnceAsync_drains_an_interval_occurrence_while_the_result_reports_more_work()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 5, 8, 0, 0, TimeSpan.Zero));
        var counter = new DrainCounter();
        var services = new ServiceCollection();
        services.AddSingleton(counter);
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(messaging => messaging.UseTimeProvider(clock));
            registry.AddCommands(commands => commands
                .Register<DrainCommandHandler>()
                .AddRecurring(() => new DrainCommand(), host => host.Interval = TimeSpan.FromHours(1)));
        });
        var provider = services.BuildServiceProvider();
        await using var disposeProvider = provider.ConfigureAwait(false);
        var runner = provider.GetRequiredService<IRecurringCommandRunner>();

        // Each call runs the same still-due occurrence once more instead of waiting out the interval.
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        counter.Count.Should().Be(1);
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        counter.Count.Should().Be(2);
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        counter.Count.Should().Be(3);

        // The third pass reported no more work, so the occurrence advanced to the next interval.
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        counter.Count.Should().Be(3);

        clock.Advance(TimeSpan.FromHours(1));
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        counter.Count.Should().Be(4);
    }

    [Fact]
    public async Task RunDueOnceAsync_drains_a_scheduled_occurrence_without_recording_it_until_work_is_done()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 5, 8, 0, 0, TimeSpan.Zero));
        var counter = new DrainCounter();
        var services = new ServiceCollection();
        services.AddSingleton(counter);
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(messaging => messaging.UseTimeProvider(clock));
            registry.AddCommands(commands => commands
                .Register<ScheduledDrainCommandHandler>()
                .AddRecurring(
                    () => new ScheduledDrainCommand(),
                    host => host.Schedule = RecurringSchedules.DailyAt(new TimeOnly(9, 0))));
        });
        var provider = services.BuildServiceProvider();
        await using var disposeProvider = provider.ConfigureAwait(false);
        var runner = provider.GetRequiredService<IRecurringCommandRunner>();

        clock.Advance(TimeSpan.FromHours(1));
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        counter.Count.Should().Be(1);

        // Still the same occurrence: the draining pass was neither recorded nor advanced past.
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        counter.Count.Should().Be(2);
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        counter.Count.Should().Be(2);

        clock.Advance(TimeSpan.FromDays(1));
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        counter.Count.Should().Be(3);
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        counter.Count.Should().Be(4);
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        counter.Count.Should().Be(4);
    }

    [Fact]
    public async Task RunDueOnceAsync_skips_the_occurrence_while_the_lease_is_held_by_another_instance()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 5, 8, 0, 0, TimeSpan.Zero));
        var log = new SendLog();
        var lease = new DenyingLease();
        var services = new ServiceCollection();
        services.AddSingleton(log);
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(messaging => messaging.UseTimeProvider(clock));
            registry.AddCommands(commands => commands
                .Register<HourlyCommandHandler>()
                .AddRecurring(
                    () => new HourlyCommand(),
                    host =>
                    {
                        host.Interval = TimeSpan.FromHours(1);
                        host.RequireLease = true;
                    })
                .RegisterChildModule(new DenyingLeaseModule(lease)));
        });
        var provider = services.BuildServiceProvider();
        await using var disposeProvider = provider.ConfigureAwait(false);
        var runner = provider.GetRequiredService<IRecurringCommandRunner>();

        await runner.RunDueOnceAsync().ConfigureAwait(false);
        lease.Attempts.Should().Be(1);
        log.CountOf<HourlyCommand>().Should().Be(0);

        // The skipped occurrence advanced the interval schedule, so the same instant makes no new attempt.
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        lease.Attempts.Should().Be(1);

        clock.Advance(TimeSpan.FromHours(1));
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        lease.Attempts.Should().Be(2);
        log.CountOf<HourlyCommand>().Should().Be(0);

        // Once the lease is granted the next due occurrence sends normally.
        lease.Grant = true;
        clock.Advance(TimeSpan.FromHours(1));
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        log.CountOf<HourlyCommand>().Should().Be(1);
    }

    [Fact]
    public async Task RunDueOnceAsync_fires_one_catch_up_pass_for_a_recent_missed_occurrence()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 5, 8, 0, 0, TimeSpan.Zero));
        var log = new SendLog();
        var services = new ServiceCollection();
        services.AddSingleton(log);
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(messaging => messaging.UseTimeProvider(clock));
            registry.AddCommands(commands => commands
                .Register<ScheduledCommandHandler>()
                .AddRecurring(
                    () => new ScheduledCommand(),
                    host =>
                    {
                        host.Schedule = RecurringSchedules.DailyAt(new TimeOnly(9, 0));
                        host.MissedOccurrencePolicy =
                            new RecurringMissedOccurrencePolicy.FireOnce(TimeSpan.FromHours(2));
                    }));
        });
        var provider = services.BuildServiceProvider();
        await using var disposeProvider = provider.ConfigureAwait(false);
        var runner = provider.GetRequiredService<IRecurringCommandRunner>();

        // Two daily occurrences pass while nobody calls the runner; only the most recent is inside the window.
        clock.Advance(TimeSpan.FromHours(26));
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        log.CountOf<ScheduledCommand>().Should().Be(1);

        await runner.RunDueOnceAsync().ConfigureAwait(false);
        log.CountOf<ScheduledCommand>().Should().Be(2);

        await runner.RunDueOnceAsync().ConfigureAwait(false);
        log.CountOf<ScheduledCommand>().Should().Be(2);
    }

    [Fact]
    public async Task RunDueOnceAsync_sends_once_per_tenant_and_not_again_until_due()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 5, 8, 0, 0, TimeSpan.Zero));
        var log = new TenantSendLog();
        var source = new FixedTenantSource();
        var services = new ServiceCollection();
        services.AddSingleton(log);
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(messaging => messaging.UseTimeProvider(clock));
            registry.AddCommands(commands => commands
                .Register<TenantProbeCommandHandler>()
                .AddRecurringForEachTenant(
                    tenant => new TenantProbeCommand(tenant),
                    source,
                    host => host.Interval = TimeSpan.FromHours(1)));
        });
        var provider = services.BuildServiceProvider();
        await using var disposeProvider = provider.ConfigureAwait(false);
        var runner = provider.GetRequiredService<IRecurringCommandRunner>();

        await runner.RunDueOnceAsync().ConfigureAwait(false);
        log.Tenants.Should().Equal("alpha", "beta");

        await runner.RunDueOnceAsync().ConfigureAwait(false);
        log.Tenants.Should().Equal("alpha", "beta");

        clock.Advance(TimeSpan.FromHours(1));
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        log.Tenants.Should().Equal("alpha", "beta", "alpha", "beta");
    }

    [Fact]
    public async Task RunDueOnceAsync_sends_a_batch_once_and_not_again_until_due()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 5, 8, 0, 0, TimeSpan.Zero));
        var log = new BatchSendLog();
        var services = new ServiceCollection();
        services.AddSingleton(log);
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(messaging => messaging.UseTimeProvider(clock));
            registry.AddCommands(commands => commands
                .Register<BatchProbeCommandHandler>()
                .AddRecurringBatch<BatchProbeSource>(host => host.Interval = TimeSpan.FromHours(1)));
        });
        var provider = services.BuildServiceProvider();
        await using var disposeProvider = provider.ConfigureAwait(false);
        var runner = provider.GetRequiredService<IRecurringCommandRunner>();

        await runner.RunDueOnceAsync().ConfigureAwait(false);
        log.Names.Should().Equal("one", "two");

        await runner.RunDueOnceAsync().ConfigureAwait(false);
        log.Names.Should().Equal("one", "two");

        clock.Advance(TimeSpan.FromHours(1));
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        log.Names.Should().Equal("one", "two", "one", "two");
    }

    [Fact]
    public async Task RunDueOnceAsync_stamps_the_recurring_schedule_cause_and_runs_as_a_root_mediation()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 5, 8, 0, 0, TimeSpan.Zero));
        var log = new CauseLog();
        var services = new ServiceCollection();
        services.AddSingleton(log);
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(messaging => messaging.UseTimeProvider(clock));
            registry.AddCommands(commands => commands
                .Register<CauseScheduledCommandHandler>()
                .Register<CauseScheduledCompletionHandler>()
                .AddRecurring(
                    () => new CauseScheduledCommand(),
                    host => host.Schedule = RecurringSchedules.DailyAt(new TimeOnly(9, 0))));
        });
        var provider = services.BuildServiceProvider();
        await using var disposeProvider = provider.ConfigureAwait(false);
        var runner = provider.GetRequiredService<IRecurringCommandRunner>();

        clock.Advance(TimeSpan.FromHours(1));

        // An ambient outer mediation must not become the parent of the recurring send.
        using (AmbientExecutionContext.CreateScope(new TestExecutionContext(ExecutionIdentity.ForTenant("outer"))))
        {
            await runner.RunDueOnceAsync().ConfigureAwait(false);
        }

        var loopName = typeof(CauseScheduledCommand).FullName;
        var expectedCausation = $"{loopName}/20260105T090000Z";
        log.Causes.Should().ContainSingle();
        var observed = log.Causes.Single();
        observed.Cause.Should().NotBeNull();
        observed.Cause!.Source.Should().Be(MediationCauseSource.RecurringSchedule);
        observed.Cause.CorrelationId.Should().Be(loopName);
        observed.Cause.CausationId.Should().Be(expectedCausation);
        observed.ParentWasNull.Should().BeTrue();
        observed.TenantId.Should().NotBe("outer");

        // The completion stage observes the same cause through the mediation's execution context.
        log.CompletionCauses.Should().ContainSingle();
        log.CompletionCauses.Single().Should().Be(observed.Cause);
    }

    [Fact]
    public async Task RunDueOnceAsync_does_not_resend_an_occurrence_the_hosted_loop_already_fired()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 5, 8, 0, 0, TimeSpan.Zero));
        var log = new WaitableSendLog();
        var services = new ServiceCollection();
        services.AddSingleton(log);
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(messaging => messaging.UseTimeProvider(clock));
            registry.AddCommands(commands => commands
                .Register<SharedStateCommandHandler>()
                .AddRecurring(() => new SharedStateCommand(), host => host.Interval = TimeSpan.FromHours(1)));
        });
        var provider = services.BuildServiceProvider();
        await using var disposeProvider = provider.ConfigureAwait(false);
        var runner = provider.GetRequiredService<IRecurringCommandRunner>();
        var loop = provider.GetRequiredService<RecurringCommandBackgroundService<SharedStateCommand>>();
        using var cancellation = new CancellationTokenSource();

        var run = loop.ExecuteAsync(cancellation.Token);
        await log.WaitForCountAsync<SharedStateCommand>(1).ConfigureAwait(false);

        // The loop fired this occurrence and published the shared next instant before releasing its gate.
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        log.CountOf<SharedStateCommand>().Should().Be(1);

        clock.Advance(TimeSpan.FromHours(1));
        await log.WaitForCountAsync<SharedStateCommand>(2).ConfigureAwait(false);

        await runner.RunDueOnceAsync().ConfigureAwait(false);
        log.CountOf<SharedStateCommand>().Should().Be(2);

        await cancellation.CancelAsync().ConfigureAwait(false);
        await run.ConfigureAwait(false);
    }

    [Fact]
    public async Task Hosted_loop_does_not_resend_an_occurrence_the_runner_already_fired()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 5, 8, 0, 0, TimeSpan.Zero));
        var log = new WaitableSendLog();
        var services = new ServiceCollection();
        services.AddSingleton(log);
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(messaging => messaging.UseTimeProvider(clock));
            registry.AddCommands(commands => commands
                .Register<SharedStateCommandHandler>()
                .AddRecurring(() => new SharedStateCommand(), host => host.Interval = TimeSpan.FromHours(1)));
        });
        var provider = services.BuildServiceProvider();
        await using var disposeProvider = provider.ConfigureAwait(false);
        var runner = provider.GetRequiredService<IRecurringCommandRunner>();
        var loop = provider.GetRequiredService<RecurringCommandBackgroundService<SharedStateCommand>>();

        await runner.RunDueOnceAsync().ConfigureAwait(false);
        log.CountOf<SharedStateCommand>().Should().Be(1);

        using var cancellation = new CancellationTokenSource();
        var run = loop.ExecuteAsync(cancellation.Token);

        // The loop adopts the runner's shared schedule and waits for its next instant instead of firing now.
        await runner.RunDueOnceAsync().ConfigureAwait(false);
        log.CountOf<SharedStateCommand>().Should().Be(1);

        clock.Advance(TimeSpan.FromHours(1));
        await log.WaitForCountAsync<SharedStateCommand>(2).ConfigureAwait(false);

        await cancellation.CancelAsync().ConfigureAwait(false);
        await run.ConfigureAwait(false);
    }

    private sealed class SendLog
    {
        private readonly Dictionary<Type, int> _counts = [];

        public int CountOf<TCommand>()
        {
            return _counts.GetValueOrDefault(typeof(TCommand));
        }

        public void Record<TCommand>()
        {
            _counts[typeof(TCommand)] = CountOf<TCommand>() + 1;
        }
    }

    private sealed class HourlyCommand : ICommand;

    private sealed class TwoHourlyCommand : ICommand;

    private sealed class ScheduledCommand : ICommand;

    private sealed class HourlyCommandHandler : ICommandHandler<HourlyCommand>
    {
        private readonly SendLog _log;

        public HourlyCommandHandler(SendLog log)
        {
            _log = log;
        }

        public Task HandleAsync(HourlyCommand message, CancellationToken cancellationToken = default)
        {
            _log.Record<HourlyCommand>();
            return Task.CompletedTask;
        }
    }

    private sealed class TwoHourlyCommandHandler : ICommandHandler<TwoHourlyCommand>
    {
        private readonly SendLog _log;

        public TwoHourlyCommandHandler(SendLog log)
        {
            _log = log;
        }

        public Task HandleAsync(TwoHourlyCommand message, CancellationToken cancellationToken = default)
        {
            _log.Record<TwoHourlyCommand>();
            return Task.CompletedTask;
        }
    }

    private sealed class ScheduledCommandHandler : ICommandHandler<ScheduledCommand>
    {
        private readonly SendLog _log;

        public ScheduledCommandHandler(SendLog log)
        {
            _log = log;
        }

        public Task HandleAsync(ScheduledCommand message, CancellationToken cancellationToken = default)
        {
            _log.Record<ScheduledCommand>();
            return Task.CompletedTask;
        }
    }

    private sealed class FailingCommand : ICommand;

    private sealed class SecondFailingCommand : ICommand;

    private sealed class AfterFailureCommand : ICommand;

    private sealed class FailingCommandHandler : ICommandHandler<FailingCommand>
    {
        private readonly SendLog _log;

        public FailingCommandHandler(SendLog log)
        {
            _log = log;
        }

        public Task HandleAsync(FailingCommand message, CancellationToken cancellationToken = default)
        {
            _log.Record<FailingCommand>();
            throw new InvalidOperationException("first registration failed");
        }
    }

    private sealed class SecondFailingCommandHandler : ICommandHandler<SecondFailingCommand>
    {
        private readonly SendLog _log;

        public SecondFailingCommandHandler(SendLog log)
        {
            _log = log;
        }

        public Task HandleAsync(SecondFailingCommand message, CancellationToken cancellationToken = default)
        {
            _log.Record<SecondFailingCommand>();
            throw new InvalidOperationException("second registration failed");
        }
    }

    private sealed class AfterFailureCommandHandler : ICommandHandler<AfterFailureCommand>
    {
        private readonly SendLog _log;

        public AfterFailureCommandHandler(SendLog log)
        {
            _log = log;
        }

        public Task HandleAsync(AfterFailureCommand message, CancellationToken cancellationToken = default)
        {
            _log.Record<AfterFailureCommand>();
            return Task.CompletedTask;
        }
    }

    private sealed class DrainCounter
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public int Next()
        {
            return Interlocked.Increment(ref _count);
        }
    }

    private sealed class DrainCommand : ICommand<DrainResult>;

    private sealed record DrainResult : IRecurringWorkReport
    {
        public required bool HasMoreWork { get; init; }
    }

    private sealed class DrainCommandHandler : ICommandHandler<DrainCommand, DrainResult>
    {
        private readonly DrainCounter _counter;

        public DrainCommandHandler(DrainCounter counter)
        {
            _counter = counter;
        }

        public Task<DrainResult> HandleAsync(DrainCommand message, CancellationToken cancellationToken = default)
        {
            var ordinal = _counter.Next();
            return Task.FromResult(new DrainResult { HasMoreWork = ordinal < 3 });
        }
    }

    private sealed class ScheduledDrainCommand : ICommand<ScheduledDrainResult>;

    private sealed record ScheduledDrainResult : IRecurringWorkReport
    {
        public required bool HasMoreWork { get; init; }
    }

    private sealed class ScheduledDrainCommandHandler : ICommandHandler<ScheduledDrainCommand, ScheduledDrainResult>
    {
        private readonly DrainCounter _counter;

        public ScheduledDrainCommandHandler(DrainCounter counter)
        {
            _counter = counter;
        }

        public Task<ScheduledDrainResult> HandleAsync(
            ScheduledDrainCommand message,
            CancellationToken cancellationToken = default)
        {
            var ordinal = _counter.Next();
            return Task.FromResult(new ScheduledDrainResult { HasMoreWork = ordinal % 2 == 1 });
        }
    }

    private sealed class DenyingLease : IRecurringCommandLease
    {
        private int _attempts;

        public bool Grant { get; set; }

        public int Attempts => Volatile.Read(ref _attempts);

        public Task<IRecurringCommandLeaseHandle?> TryAcquireAsync(string leaseName, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _attempts);
            return Task.FromResult<IRecurringCommandLeaseHandle?>(Grant ? new GrantHandle() : null);
        }

        private sealed class GrantHandle : IRecurringCommandLeaseHandle
        {
            public CancellationToken LeaseLost => CancellationToken.None;

            public ValueTask DisposeAsync()
            {
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class DenyingLeaseModule : IModule
    {
        private readonly IRecurringCommandLease _lease;

        public DenyingLeaseModule(IRecurringCommandLease lease)
        {
            _lease = lease;
        }

        public void Build(IModuleConfiguration configuration)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(IRecurringCommandLease), _lease));
        }
    }

    private sealed class TenantProbeCommand : ICommand
    {
        public TenantProbeCommand(string tenant)
        {
            Tenant = tenant;
        }

        public string Tenant { get; }
    }

    private sealed class TenantSendLog
    {
        private readonly List<string> _tenants = [];

        public IReadOnlyList<string> Tenants
        {
            get
            {
                lock (_tenants)
                {
                    return [.. _tenants];
                }
            }
        }

        public void Record(string tenant)
        {
            lock (_tenants)
            {
                _tenants.Add(tenant);
            }
        }
    }

    private sealed class TenantProbeCommandHandler : ICommandHandler<TenantProbeCommand>
    {
        private readonly TenantSendLog _log;

        public TenantProbeCommandHandler(TenantSendLog log)
        {
            _log = log;
        }

        public Task HandleAsync(TenantProbeCommand message, CancellationToken cancellationToken = default)
        {
            _log.Record(message.Tenant);
            return Task.CompletedTask;
        }
    }

    private sealed class FixedTenantSource : IRecurringTenantSource
    {
        public async IAsyncEnumerable<string> GetTenantsAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask.ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            yield return "alpha";
            yield return "beta";
        }
    }

    private sealed class BatchProbeCommand : ICommand
    {
        public BatchProbeCommand(string name)
        {
            Name = name;
        }

        public string Name { get; }
    }

    private sealed class BatchSendLog
    {
        private readonly List<string> _names = [];

        public IReadOnlyList<string> Names
        {
            get
            {
                lock (_names)
                {
                    return [.. _names];
                }
            }
        }

        public void Record(string name)
        {
            lock (_names)
            {
                _names.Add(name);
            }
        }
    }

    private sealed class BatchProbeCommandHandler : ICommandHandler<BatchProbeCommand>
    {
        private readonly BatchSendLog _log;

        public BatchProbeCommandHandler(BatchSendLog log)
        {
            _log = log;
        }

        public Task HandleAsync(BatchProbeCommand message, CancellationToken cancellationToken = default)
        {
            _log.Record(message.Name);
            return Task.CompletedTask;
        }
    }

    private sealed class BatchProbeSource : IRecurringCommandBatchSource
    {
        public Task<RecurringCommandBatch> CreateBatchAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(RecurringCommandBatch.From(
                [new BatchProbeCommand("one"), new BatchProbeCommand("two")]));
        }
    }

    private sealed class CauseScheduledCommand : ICommand;

    private sealed record ObservedCause(MediationCause? Cause, bool ParentWasNull, string? TenantId);

    private sealed class CauseLog
    {
        private readonly List<ObservedCause> _causes = [];
        private readonly List<MediationCause?> _completionCauses = [];

        public IReadOnlyList<ObservedCause> Causes
        {
            get
            {
                lock (_causes)
                {
                    return [.. _causes];
                }
            }
        }

        public IReadOnlyList<MediationCause?> CompletionCauses
        {
            get
            {
                lock (_completionCauses)
                {
                    return [.. _completionCauses];
                }
            }
        }

        public void Record(ObservedCause observed)
        {
            lock (_causes)
            {
                _causes.Add(observed);
            }
        }

        public void RecordCompletion(MediationCause? cause)
        {
            lock (_completionCauses)
            {
                _completionCauses.Add(cause);
            }
        }
    }

    private sealed class CauseScheduledCommandHandler : ICommandHandler<CauseScheduledCommand>
    {
        private readonly CauseLog _log;

        public CauseScheduledCommandHandler(CauseLog log)
        {
            _log = log;
        }

        public Task HandleAsync(CauseScheduledCommand message, CancellationToken cancellationToken = default)
        {
            var current = AmbientExecutionContext.Current;
            _log.Record(new ObservedCause(current.Cause, current.Parent is null, current.Identity.TenantId));
            return Task.CompletedTask;
        }
    }

    private sealed class CauseScheduledCompletionHandler : ICommandCompletionHandler<CauseScheduledCommand>
    {
        private readonly CauseLog _log;

        public CauseScheduledCompletionHandler(CauseLog log)
        {
            _log = log;
        }

        public Task HandleCompletionAsync(
            MessageCompletionContext<CauseScheduledCommand> context,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(context);
            _log.RecordCompletion(AmbientExecutionContext.Current.Cause);
            return Task.CompletedTask;
        }
    }

    private sealed class SharedStateCommand : ICommand;

    private sealed class SharedStateCommandHandler : ICommandHandler<SharedStateCommand>
    {
        private readonly WaitableSendLog _log;

        public SharedStateCommandHandler(WaitableSendLog log)
        {
            _log = log;
        }

        public Task HandleAsync(SharedStateCommand message, CancellationToken cancellationToken = default)
        {
            _log.Record<SharedStateCommand>();
            return Task.CompletedTask;
        }
    }

    private sealed class WaitableSendLog : IDisposable
    {
        private readonly Dictionary<Type, int> _counts = [];
        private readonly SemaphoreSlim _signal = new(0);

        public void Dispose()
        {
            _signal.Dispose();
        }

        public int CountOf<TCommand>()
        {
            lock (_counts)
            {
                return _counts.GetValueOrDefault(typeof(TCommand));
            }
        }

        public void Record<TCommand>()
        {
            lock (_counts)
            {
                _counts[typeof(TCommand)] = _counts.GetValueOrDefault(typeof(TCommand)) + 1;
            }

            _signal.Release();
        }

        public async Task WaitForCountAsync<TCommand>(int target)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

            while (CountOf<TCommand>() < target)
            {
                await _signal.WaitAsync(timeout.Token).ConfigureAwait(false);
            }
        }
    }
}

