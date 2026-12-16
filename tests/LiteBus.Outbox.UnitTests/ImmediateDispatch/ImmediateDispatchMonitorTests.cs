using LiteBus.Events;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Dispatch.InProcess;
using LiteBus.Outbox.ImmediateDispatch;
using LiteBus.Outbox.Storage.InMemory;
using LiteBus.Runtime.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Outbox.UnitTests.ImmediateDispatch;

/// <summary>
///     Verifies the immediate dispatch monitor counts background dispatches and completes waits at idle.
/// </summary>
public sealed class ImmediateDispatchMonitorTests
{
    /// <summary>
    ///     Verifies a tracked dispatch holds the count above zero until it finishes.
    /// </summary>
    [Fact]
    public async Task Track_should_hold_in_flight_until_the_task_finishes()
    {
        var monitor = new OutboxImmediateDispatchMonitor();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        monitor.InFlightCount.Should().Be(0);
        monitor.Track(gate.Task);
        monitor.InFlightCount.Should().Be(1);

        var wait = monitor.WaitForInFlightAsync();
        wait.IsCompleted.Should().BeFalse();

        gate.SetResult();

        await wait.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        monitor.InFlightCount.Should().Be(0);
    }

    /// <summary>
    ///     Verifies cancelling a wait leaves the tracked dispatch running.
    /// </summary>
    [Fact]
    public async Task WaitForInFlightAsync_when_cancelled_should_throw_and_keep_tracking()
    {
        var monitor = new OutboxImmediateDispatchMonitor();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.Track(gate.Task);

        using var cts = new CancellationTokenSource();
        var wait = monitor.WaitForInFlightAsync(cts.Token);
        cts.Cancel();

        var act = () => wait;
        await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
        monitor.InFlightCount.Should().Be(1);

        gate.SetResult();

        await monitor.WaitForInFlightAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        monitor.InFlightCount.Should().Be(0);
    }

    /// <summary>
    ///     Verifies the background commit listener resolved through dependency injection tracks its dispatch task in the shared monitor singleton.
    /// </summary>
    [Fact]
    public async Task Background_listener_should_track_dispatch_in_supplied_monitor()
    {
        var dispatcher = new BlockingOutboxDispatcher();

        using var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.Modules.Register(new UnitOfWorkStubModule());

                registry.AddMessaging(_ => { });

                registry.AddEvents(_ => { });

                registry.AddOutbox(builder =>
                {
                    builder.UseInMemoryStorage();
                    builder.UseFixedOutboxDispatcher(dispatcher);
                    builder.EnableImmediateDispatch(options =>
                        options.Mode = OutboxImmediateDispatchMode.Background);
                });
            })
            .BuildServiceProvider();

        var store = provider.GetRequiredService<InMemoryOutboxStore>();
        var envelope = new OutboxEnvelope
        {
            Id = Guid.NewGuid(),
            ContractName = "lineage.probe",
            ContractVersion = 1,
            Payload = "{}",
            CreatedAt = DateTimeOffset.UtcNow,
            Status = OutboxStatus.Pending,
            AttemptCount = 0
        };

        await store.AddAsync(envelope, CancellationToken.None).ConfigureAwait(false);

        var monitor = provider.GetRequiredService<IOutboxImmediateDispatchMonitor>();
        using var scope = provider.CreateScope();
        var tracker = scope.ServiceProvider.GetRequiredService<StagedImmediateEnvelopes>();
        tracker.Add(envelope.Id);

        var listener = scope.ServiceProvider.GetServices<IUnitOfWorkCommitListener>()
            .Should().ContainSingle().Subject;
        listener.Should().BeOfType<OutboxImmediateDispatchListener>();

        try
        {
            await listener.OnCommittedAsync(CancellationToken.None).ConfigureAwait(false);
            monitor.InFlightCount.Should().Be(1);

            await dispatcher.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

            var wait = monitor.WaitForInFlightAsync();
            wait.IsCompleted.Should().BeFalse();

            dispatcher.Release();
            await wait.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

            monitor.InFlightCount.Should().Be(0);
        }
        finally
        {
            dispatcher.Release();
        }
    }

    /// <summary>
    ///     Verifies immediate dispatch composition registers one shared monitor singleton.
    /// </summary>
    [Fact]
    public void EnableImmediateDispatch_should_register_shared_monitor_singleton()
    {
        using var provider = new ServiceCollection().AddLiteBus(registry =>
        {
            registry.Modules.Register(new UnitOfWorkStubModule());

            registry.AddMessaging(_ => { });
            registry.AddEvents(_ => { });

            registry.AddOutbox(builder =>
            {
                builder.UseInMemoryStorage();
                builder.UseInProcessDispatch();
                builder.EnableImmediateDispatch();
            });
        }).BuildServiceProvider();

        var first = provider.GetRequiredService<IOutboxImmediateDispatchMonitor>();
        var second = provider.GetRequiredService<IOutboxImmediateDispatchMonitor>();

        first.Should().BeSameAs(second);
        first.InFlightCount.Should().Be(0);
    }

    /// <summary>
    ///     Registers a unit of work so immediate dispatch compositions declare one without the command module.
    /// </summary>
    private sealed class UnitOfWorkStubModule : IModule
    {
        /// <inheritdoc />
        public void Build(IModuleConfiguration configuration)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(IUnitOfWork),
                typeof(StubUnitOfWork),
                InstanceLifetime.Scoped));
        }
    }

    /// <summary>
    ///     A unit of work that commits without touching storage.
    /// </summary>
    private sealed class StubUnitOfWork : IUnitOfWork
    {
        /// <inheritdoc />
        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     A dispatcher that signals entry and blocks until the test releases it.
    /// </summary>
    private sealed class BlockingOutboxDispatcher : IOutboxDispatcher
    {
        /// <summary>
        ///     Gets the signal completed when dispatch starts.
        /// </summary>
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        ///     The gate holding dispatch open until the test releases it.
        /// </summary>
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc />
        public async Task DispatchAsync(OutboxEnvelope message, CancellationToken cancellationToken = default)
        {
            Entered.TrySetResult();
            await _gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        ///     Releases the blocked dispatch.
        /// </summary>
        public void Release()
        {
            _gate.TrySetResult();
        }
    }
}
