using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Commands.Recurring;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Runtime.UnitTests.Recurring;

/// <summary>
///     Covers the typed recurring batch source contract: typed batches carry commands without casts, propagate
///     <see cref="IRecurringWorkReport.HasMoreWork" />, and dispatch every command through the loop.
/// </summary>
public sealed class TypedRecurringCommandBatchSourceTests
{
    [Fact]
    public void From_commands_preserves_count_and_HasMoreWork()
    {
        var commands = new[]
        {
            new TypedBatchCommand { Name = "first" },
            new TypedBatchCommand { Name = "second" },
        };

        var batch = RecurringCommandBatch<TypedBatchCommand>.From(commands, hasMoreWork: true);

        batch.Items.Should().HaveCount(2);
        batch.Items[0].Name.Should().Be("first");
        batch.Items[1].Name.Should().Be("second");
        batch.HasMoreWork.Should().BeTrue();
        batch.Isolation.Should().Be(RecurringBatchIsolation.Atomic);
    }

    [Fact]
    public void Empty_has_no_items()
    {
        RecurringCommandBatch<TypedBatchCommand>.Empty.Items.Should().BeEmpty();
        RecurringCommandBatch<TypedBatchCommand>.Empty.HasMoreWork.Should().BeFalse();
    }

    [Fact]
    public void Typed_batch_converts_to_non_generic_preserving_HasMoreWork()
    {
        var typed = RecurringCommandBatch<TypedBatchCommand>.From(
            [new TypedBatchCommand { Name = "only" }],
            hasMoreWork: true);

        RecurringCommandBatch nonTyped = typed;

        nonTyped.Items.Should().HaveCount(1);
        nonTyped.Items[0].Command.Should().BeOfType<TypedBatchCommand>();
        nonTyped.HasMoreWork.Should().BeTrue();
        nonTyped.Isolation.Should().Be(RecurringBatchIsolation.Atomic);
    }

    [Fact]
    public void Typed_batch_preserves_PerItem_isolation_through_conversion()
    {
        var typed = RecurringCommandBatch<TypedBatchCommand>.From(
            [new TypedBatchCommand { Name = "one" }],
            hasMoreWork: false,
            RecurringBatchIsolation.PerItem);

        RecurringCommandBatch nonTyped = typed;

        typed.Isolation.Should().Be(RecurringBatchIsolation.PerItem);
        nonTyped.Isolation.Should().Be(RecurringBatchIsolation.PerItem);
        nonTyped.HasMoreWork.Should().BeFalse();
    }

    [Fact]
    public async Task Typed_source_dispatches_every_command()
    {
        var log = new TypedBatchLog();
        await using var serviceProvider = BuildProvider(log);

        var service = serviceProvider.GetRequiredService<RecurringCommandBatchBackgroundService<TypedBatchSource>>();
        using var cancellation = new CancellationTokenSource();

        var run = service.ExecuteAsync(cancellation.Token);
        await log.WaitForAttemptsAsync(2).ConfigureAwait(false);
        await cancellation.CancelAsync().ConfigureAwait(false);
        await run.ConfigureAwait(false);

        log.Attempts.Take(2).Should().Equal("first", "second");
    }

    private static ServiceProvider BuildProvider(TypedBatchLog log)
    {
        var services = new ServiceCollection();
        services.AddSingleton(log);

        return services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });

            registry.AddCommands(commands =>
            {
                commands.Register<TypedBatchCommandHandler>();
                commands.AddRecurringBatch<TypedBatchSource, TypedBatchCommand>(
                    host =>
                    {
                        host.Interval = TimeSpan.FromMilliseconds(5);
                        host.ErrorBackoff = TimeSpan.FromMilliseconds(5);
                    });
            });
        }).BuildServiceProvider();
    }

    /// <summary>
    ///     Records the names of typed batch commands the handlers observe.
    /// </summary>
    public sealed class TypedBatchLog : IDisposable
    {
        private readonly List<string> _attempts = [];
        private readonly SemaphoreSlim _signal = new(0);

        public IReadOnlyList<string> Attempts
        {
            get
            {
                lock (_attempts)
                {
                    return [.. _attempts];
                }
            }
        }

        public void Record(string name)
        {
            lock (_attempts)
            {
                _attempts.Add(name);
            }

            _signal.Release();
        }

        public async Task WaitForAttemptsAsync(int target)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

            while (Attempts.Count < target)
            {
                await _signal.WaitAsync(timeout.Token).ConfigureAwait(false);
            }
        }

        public void Dispose()
        {
            _signal.Dispose();
        }
    }

    /// <summary>
    ///     A typed batch command carrying a name.
    /// </summary>
    public sealed class TypedBatchCommand : ICommand
    {
        public string Name { get; init; } = "";
    }

    /// <summary>
    ///     Handles a typed batch command by recording its name.
    /// </summary>
    public sealed class TypedBatchCommandHandler : ICommandHandler<TypedBatchCommand>
    {
        private readonly TypedBatchLog _log;

        public TypedBatchCommandHandler(TypedBatchLog log)
        {
            _log = log;
        }

        public Task HandleAsync(TypedBatchCommand message, CancellationToken cancellationToken = default)
        {
            _log.Record(message.Name);
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     A typed batch source producing two commands with more work pending.
    /// </summary>
    public sealed class TypedBatchSource : IRecurringCommandBatchSource<TypedBatchCommand>
    {
        public Task<RecurringCommandBatch<TypedBatchCommand>> CreateBatchAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(RecurringCommandBatch<TypedBatchCommand>.From(
                [
                    new TypedBatchCommand { Name = "first" },
                    new TypedBatchCommand { Name = "second" },
                ],
                hasMoreWork: true));
        }
    }
}
