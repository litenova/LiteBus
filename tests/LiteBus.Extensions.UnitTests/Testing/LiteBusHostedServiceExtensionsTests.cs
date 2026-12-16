using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Storage.InMemory;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LiteBus.Extensions.UnitTests.Testing;

/// <summary>
///     Covers LiteBus hosting test helpers for disabling background services and waiting for the outbox to settle.
/// </summary>
public sealed class LiteBusHostedServiceExtensionsTests
{
    /// <summary>
    ///     Confirms disabling removes the LiteBus orchestrator hosted service from the built provider.
    /// </summary>
    [Fact]
    public void DisableLiteBusBackgroundServices_RemovesLiteBusHostedServices()
    {
        var services = CreateOutboxServices(new RecordingOutboxDispatcher());

        var result = services.DisableLiteBusBackgroundServices();

        result.Should().BeSameAs(services);
        using var provider = services.BuildServiceProvider();
        provider.GetServices<IHostedService>().Should().BeEmpty();
    }

    /// <summary>
    ///     Confirms disabling keeps hosted services the application registered itself.
    /// </summary>
    [Fact]
    public void DisableLiteBusBackgroundServices_KeepsCustomHostedServices()
    {
        var services = CreateOutboxServices(new RecordingOutboxDispatcher());
        services.AddSingleton<IHostedService, CustomHostedService>();

        services.DisableLiteBusBackgroundServices();

        using var provider = services.BuildServiceProvider();
        provider.GetServices<IHostedService>().Should().ContainSingle(service => service is CustomHostedService);
    }

    /// <summary>
    ///     Confirms a null service collection is rejected.
    /// </summary>
    [Fact]
    public void DisableLiteBusBackgroundServices_NullServices_ThrowsArgumentNullException()
    {
        IServiceCollection services = null!;

        var act = () => services.DisableLiteBusBackgroundServices();

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Confirms the outbox processor hosted service resolves when the processor is enabled.
    /// </summary>
    [Fact]
    public void GetOutboxProcessorHostedService_ResolvesAdapter_WhenProcessorEnabled()
    {
        using var provider = CreateOutboxServices(new RecordingOutboxDispatcher())
            .BuildServiceProvider();

        LiteBusHostedServiceExtensions.GetOutboxProcessorHostedService(provider).Should().NotBeNull();
    }

    /// <summary>
    ///     Confirms resolution fails when the outbox processor is not enabled.
    /// </summary>
    [Fact]
    public void GetOutboxProcessorHostedService_ThrowsInvalidOperation_WhenProcessorNotEnabled()
    {
        using var provider = CreateOutboxServices(new RecordingOutboxDispatcher(), enableProcessor: false)
            .BuildServiceProvider();

        var act = () => LiteBusHostedServiceExtensions.GetOutboxProcessorHostedService(provider);

        act.Should().Throw<InvalidOperationException>();
    }

    /// <summary>
    ///     Confirms a null provider is rejected.
    /// </summary>
    [Fact]
    public void GetOutboxProcessorHostedService_NullProvider_ThrowsArgumentNullException()
    {
        IServiceProvider provider = null!;

        var act = () => LiteBusHostedServiceExtensions.GetOutboxProcessorHostedService(provider);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Confirms the idle wait completes once the running processor loop publishes the enqueued message.
    /// </summary>
    [Fact]
    public async Task WaitForOutboxIdleAsync_PublishedByRunningLoop_CompletesAndMessageDispatched()
    {
        var dispatcher = new RecordingOutboxDispatcher();
        var provider = CreateOutboxServices(dispatcher).BuildServiceProvider();
        await using (provider.ConfigureAwait(false))
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await LiteBusHostedServiceExtensions.StartLiteBusHostedServicesAsync(provider, cts.Token)
                .ConfigureAwait(false);
            try
            {
                var outbox = provider.GetRequiredService<IOutbox>();
                var orderId = Guid.NewGuid();

                await outbox.EnqueueAsync(OutboxEnqueueItem<OrderIdleTestEvent>.From(new OrderIdleTestEvent(orderId)))
                    .ConfigureAwait(false);

                await LiteBusHostedServiceExtensions.WaitForOutboxIdleAsync(provider, TimeSpan.FromSeconds(10))
                    .ConfigureAwait(false);

                dispatcher.DispatchedEnvelopes.Should()
                    .ContainSingle(envelope => envelope.ContractName == "tests.outbox-idle.order");
            }
            finally
            {
                await LiteBusHostedServiceExtensions.StopLiteBusHostedServicesAsync(provider, CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Confirms the idle wait completes immediately when nothing is stored.
    /// </summary>
    [Fact]
    public async Task WaitForOutboxIdleAsync_AlreadyIdle_CompletesWithoutStartingHost()
    {
        var dispatcher = new RecordingOutboxDispatcher();
        var provider = CreateOutboxServices(dispatcher).BuildServiceProvider();
        await using (provider.ConfigureAwait(false))
        {
            await LiteBusHostedServiceExtensions.WaitForOutboxIdleAsync(provider, TimeSpan.FromSeconds(5))
                .ConfigureAwait(false);

            dispatcher.DispatchedEnvelopes.Should().BeEmpty();
        }
    }

    /// <summary>
    ///     Confirms the idle wait times out when a visible message is pending and no loop is running.
    /// </summary>
    [Fact]
    public async Task WaitForOutboxIdleAsync_PendingWithoutRunningLoop_ThrowsTimeoutException()
    {
        var provider = CreateOutboxServices(new RecordingOutboxDispatcher()).BuildServiceProvider();
        await using (provider.ConfigureAwait(false))
        {
            var outbox = provider.GetRequiredService<IOutbox>();
            await outbox.EnqueueAsync(OutboxEnqueueItem<OrderIdleTestEvent>.From(new OrderIdleTestEvent(Guid.NewGuid())))
                .ConfigureAwait(false);

            await Assert.ThrowsAsync<TimeoutException>(
                () => LiteBusHostedServiceExtensions.WaitForOutboxIdleAsync(provider, TimeSpan.FromMilliseconds(400)))
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Confirms future-visible messages count as idle by default.
    /// </summary>
    [Fact]
    public async Task WaitForOutboxIdleAsync_FutureVisibleIgnoredByDefault_Completes()
    {
        var provider = CreateOutboxServices(new RecordingOutboxDispatcher()).BuildServiceProvider();
        await using (provider.ConfigureAwait(false))
        {
            var outbox = provider.GetRequiredService<IOutbox>();
            await outbox.EnqueueAsync(OutboxEnqueueItem<OrderIdleTestEvent>.ScheduledAt(
                    new OrderIdleTestEvent(Guid.NewGuid()),
                    DateTimeOffset.UtcNow.AddHours(1)))
                .ConfigureAwait(false);

            await LiteBusHostedServiceExtensions.WaitForOutboxIdleAsync(provider, TimeSpan.FromSeconds(5))
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Confirms future-visible messages block the wait when they are not ignored.
    /// </summary>
    [Fact]
    public async Task WaitForOutboxIdleAsync_FutureVisibleNotIgnored_ThrowsTimeoutException()
    {
        var provider = CreateOutboxServices(new RecordingOutboxDispatcher()).BuildServiceProvider();
        await using (provider.ConfigureAwait(false))
        {
            var outbox = provider.GetRequiredService<IOutbox>();
            await outbox.EnqueueAsync(OutboxEnqueueItem<OrderIdleTestEvent>.ScheduledAt(
                    new OrderIdleTestEvent(Guid.NewGuid()),
                    DateTimeOffset.UtcNow.AddHours(1)))
                .ConfigureAwait(false);

            await Assert.ThrowsAsync<TimeoutException>(
                () => LiteBusHostedServiceExtensions.WaitForOutboxIdleAsync(
                    provider, TimeSpan.FromMilliseconds(400), ignoreFutureVisible: false)).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Confirms the idle wait stays blocked while a background immediate dispatch is in flight.
    /// </summary>
    [Fact]
    public async Task WaitForOutboxIdleAsync_WaitsForImmediateDispatchMonitor()
    {
        var monitor = new StubOutboxImmediateDispatchMonitor();
        var manager = new StubOutboxManager([]);
        IServiceProvider provider = new StubServiceProvider(new Dictionary<Type, object?>
        {
            [typeof(IOutboxManager)] = manager,
            [typeof(IOutboxImmediateDispatchMonitor)] = monitor,
            [typeof(OutboxProcessorControl)] = new OutboxProcessorControl()
        });

        var waitTask = LiteBusHostedServiceExtensions.WaitForOutboxIdleAsync(provider, TimeSpan.FromSeconds(10));

        await Task.Delay(TimeSpan.FromMilliseconds(150)).ConfigureAwait(false);
        waitTask.IsCompleted.Should().BeFalse();

        monitor.Release();

        await waitTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms the idle wait fails when a page reports more rows with a null next cursor.
    /// </summary>
    [Fact]
    public async Task WaitForOutboxIdleAsync_NullCursorWithHasMore_ThrowsInvalidOperationException()
    {
        var manager = new PagingStubOutboxManager([new OutboxMessagePage([], true, null)]);
        IServiceProvider provider = new StubServiceProvider(new Dictionary<Type, object?>
        {
            [typeof(IOutboxManager)] = manager
        });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => LiteBusHostedServiceExtensions.WaitForOutboxIdleAsync(provider, TimeSpan.FromSeconds(5)))
            .ConfigureAwait(false);

        exception.Message.Should().Contain("does not advance");
        exception.Message.Should().Contain("keyset pagination");
    }

    /// <summary>
    ///     Confirms the idle wait fails when a page repeats the cursor it was queried with.
    /// </summary>
    [Fact]
    public async Task WaitForOutboxIdleAsync_SameCursorWithHasMore_ThrowsInvalidOperationException()
    {
        var manager = new PagingStubOutboxManager(
        [
            new OutboxMessagePage([], true, "cursor-1"),
            new OutboxMessagePage([], true, "cursor-1")
        ]);
        IServiceProvider provider = new StubServiceProvider(new Dictionary<Type, object?>
        {
            [typeof(IOutboxManager)] = manager
        });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => LiteBusHostedServiceExtensions.WaitForOutboxIdleAsync(provider, TimeSpan.FromSeconds(5)))
            .ConfigureAwait(false);

        exception.Message.Should().Contain("does not advance");
        exception.Message.Should().Contain("keyset pagination");
    }

    /// <summary>
    ///     Confirms the idle wait completes when pages advance the cursor and then report no more rows.
    /// </summary>
    [Fact]
    public async Task WaitForOutboxIdleAsync_AdvancingCursors_CompletesWhenPagesAreExhausted()
    {
        var manager = new PagingStubOutboxManager(
        [
            new OutboxMessagePage([], true, "cursor-1"),
            new OutboxMessagePage([], false, null)
        ]);
        IServiceProvider provider = new StubServiceProvider(new Dictionary<Type, object?>
        {
            [typeof(IOutboxManager)] = manager
        });

        await LiteBusHostedServiceExtensions.WaitForOutboxIdleAsync(provider, TimeSpan.FromSeconds(5))
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms the idle wait fails fast when the provider has no outbox manager.
    /// </summary>
    [Fact]
    public async Task WaitForOutboxIdleAsync_MissingOutboxManager_ThrowsInvalidOperationException()
    {
        IServiceProvider provider = new StubServiceProvider(new Dictionary<Type, object?>());

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => LiteBusHostedServiceExtensions.WaitForOutboxIdleAsync(provider, TimeSpan.FromSeconds(5)))
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms a null provider is rejected.
    /// </summary>
    [Fact]
    public async Task WaitForOutboxIdleAsync_NullProvider_ThrowsArgumentNullException()
    {
        IServiceProvider provider = null!;

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => LiteBusHostedServiceExtensions.WaitForOutboxIdleAsync(provider, TimeSpan.FromSeconds(5)))
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms a negative timeout that is not the infinite timeout is rejected.
    /// </summary>
    [Fact]
    public async Task WaitForOutboxIdleAsync_NegativeTimeout_ThrowsArgumentOutOfRangeException()
    {
        IServiceProvider provider = new StubServiceProvider(new Dictionary<Type, object?>());

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => LiteBusHostedServiceExtensions.WaitForOutboxIdleAsync(provider, TimeSpan.FromMilliseconds(-2)))
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Builds an outbox service collection backed by in-memory storage and the recording dispatcher.
    /// </summary>
    /// <param name="dispatcher">The dispatcher that records dispatched envelopes.</param>
    /// <param name="enableProcessor">Whether the outbox processor loop is enabled.</param>
    /// <returns>The service collection holding the composition.</returns>
    private static IServiceCollection CreateOutboxServices(RecordingOutboxDispatcher dispatcher, bool enableProcessor = true)
    {
        var services = new ServiceCollection();
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });
            registry.AddOutbox(outbox =>
            {
                outbox.Contracts.Register<OrderIdleTestEvent>("tests.outbox-idle.order");
                outbox.UseProcessorOptions(new OutboxProcessorOptions
                {
                    BatchSize = 10,
                    LeaseOwner = "outbox-idle-test",
                    Retry = new RetryOptions { UseJitter = false }
                });
                outbox.UseInMemoryStorage();
                outbox.RegisterDispatcher(new RecordingDispatchModule(dispatcher));
                if (enableProcessor)
                {
                    outbox.EnableOutboxProcessor(options => options.PollInterval = TimeSpan.FromMilliseconds(50));
                }
            });
        });
        return services;
    }

    /// <summary>
    ///     The event stored by the idle wait tests.
    /// </summary>
    /// <param name="OrderId">The order identifier carried by the event.</param>
    public sealed record OrderIdleTestEvent(Guid OrderId);

    private sealed class RecordingOutboxDispatcher : IOutboxDispatcher
    {
        private readonly ConcurrentQueue<OutboxEnvelope> _dispatchedEnvelopes = new();

        public IReadOnlyList<OutboxEnvelope> DispatchedEnvelopes => _dispatchedEnvelopes.ToArray();

        public Task DispatchAsync(OutboxEnvelope message, CancellationToken cancellationToken = default)
        {
            _dispatchedEnvelopes.Enqueue(message);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingDispatchModule : IOutboxDispatcherModule
    {
        private readonly RecordingOutboxDispatcher _dispatcher;

        public RecordingDispatchModule(RecordingOutboxDispatcher dispatcher)
        {
            _dispatcher = dispatcher;
        }

        public void Build(IModuleConfiguration configuration)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(IOutboxDispatcher), _dispatcher));
        }
    }

    private sealed class CustomHostedService : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }

    private sealed class StubOutboxManager : IOutboxManager
    {
        private readonly IReadOnlyList<OutboxEnvelope> _items;

        public StubOutboxManager(IReadOnlyList<OutboxEnvelope> items)
        {
            _items = items;
        }

        public Task<OutboxMessagePage> QueryAsync(
            OutboxMessageFilter filter,
            OutboxMessagePageRequest pageRequest,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new OutboxMessagePage(_items, false, null));
        }

        public Task<OutboxEnvelope?> GetMessageAsync(Guid messageId, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<int> RequeueDeadLettersAsync(CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<RequeueResult> RequeueAsync(IReadOnlyList<Guid> messageIds, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<int> PurgeAsync(
            OutboxMessageFilter filter,
            bool confirm = false,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyDictionary<OutboxStatus, int>> GetStatusCountsAsync(CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyList<OutboxFailureSummary>> GetFailureSummaryAsync(CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<StoreSchemaInfo> GetSchemaInfoAsync(CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<RetentionRunStatus> GetRetentionStatusAsync(CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<int> RunRetentionPurgeAsync(CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class PagingStubOutboxManager : IOutboxManager
    {
        private readonly Queue<OutboxMessagePage> _pages;

        public PagingStubOutboxManager(IReadOnlyList<OutboxMessagePage> pages)
        {
            _pages = new Queue<OutboxMessagePage>(pages);
        }

        public Task<OutboxMessagePage> QueryAsync(
            OutboxMessageFilter filter,
            OutboxMessagePageRequest pageRequest,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_pages.Dequeue());
        }

        public Task<OutboxEnvelope?> GetMessageAsync(Guid messageId, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<int> RequeueDeadLettersAsync(CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<RequeueResult> RequeueAsync(IReadOnlyList<Guid> messageIds, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<int> PurgeAsync(
            OutboxMessageFilter filter,
            bool confirm = false,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyDictionary<OutboxStatus, int>> GetStatusCountsAsync(CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyList<OutboxFailureSummary>> GetFailureSummaryAsync(CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<StoreSchemaInfo> GetSchemaInfoAsync(CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<RetentionRunStatus> GetRetentionStatusAsync(CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<int> RunRetentionPurgeAsync(CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class StubOutboxImmediateDispatchMonitor : IOutboxImmediateDispatchMonitor
    {
        private readonly TaskCompletionSource _idleSignal =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _inFlightCount = 1;

        public int InFlightCount => _inFlightCount;

        public async Task WaitForInFlightAsync(CancellationToken cancellationToken = default)
        {
            if (_inFlightCount == 0)
            {
                return;
            }

            await _idleSignal.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        public void Release()
        {
            _inFlightCount = 0;
            _idleSignal.TrySetResult();
        }
    }

    private sealed class StubServiceProvider : IServiceProvider
    {
        private readonly IReadOnlyDictionary<Type, object?> _services;

        public StubServiceProvider(IReadOnlyDictionary<Type, object?> services)
        {
            _services = services;
        }

        public object? GetService(Type serviceType)
        {
            return _services.TryGetValue(serviceType, out var service) ? service : null;
        }
    }
}
