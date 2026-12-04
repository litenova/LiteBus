using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Commands.Recurring;
using System.Runtime.CompilerServices;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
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
}
