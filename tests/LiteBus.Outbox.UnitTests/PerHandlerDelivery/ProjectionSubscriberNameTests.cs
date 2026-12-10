using LiteBus.Events;
using LiteBus.Events.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Dispatch.InProcess;
using LiteBus.Outbox.Storage.InMemory;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;
using LiteBus.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Outbox.UnitTests.PerHandlerDelivery;

/// <summary>
///     Verifies that per-handler outbox delivery records projection envelopes under the projection's
///     subscriber name and redispatches them to the projection.
/// </summary>
[Collection("Sequential")]
public sealed class ProjectionSubscriberNameTests : LiteBusTestBase
{
    /// <summary>
    ///     Verifies that one enqueue writes one envelope per projection, each recorded under the
    ///     projection's subscriber name rather than the adapter's full type name.
    /// </summary>
    [Fact]
    public async Task EnqueueAsync_should_record_projection_envelopes_under_projection_names()
    {
        var provider = BuildProvider();
        var outbox = provider.GetRequiredService<IOutbox>();

        await outbox.EnqueueAsync(
            OutboxEnqueueItem<StockEntryPlaced>.From(new StockEntryPlaced("sku-1"))).ConfigureAwait(false);

        provider.GetRequiredService<InMemoryOutboxStore>().GetAll()
            .Select(envelope => envelope.Handler)
            .Should().BeEquivalentTo("warehouse.stock-lines", "warehouse.open-items", "ledger.clerk");
    }

    /// <summary>
    ///     Verifies that redispatch matches the recorded projection names back to their projections
    ///     and publishes every envelope.
    /// </summary>
    [Fact]
    public async Task Drain_should_apply_projections_matched_by_subscriber_name()
    {
        var provider = BuildProvider();
        var outbox = provider.GetRequiredService<IOutbox>();

        await outbox.EnqueueAsync(
            OutboxEnqueueItem<StockEntryPlaced>.From(new StockEntryPlaced("sku-1"))).ConfigureAwait(false);

        await ProcessorPassHelpers.DrainOutboxAsync(provider).ConfigureAwait(false);

        var store = provider.GetRequiredService<InMemoryOutboxStore>();
        store.GetAll().Should().OnlyContain(envelope => envelope.Status == OutboxStatus.Published);

        var projections = provider.GetRequiredService<InMemoryProjectionStore>();
        projections.Load<StockLine, string>("sku-1").Should().Be(new StockLine("sku-1"));
        projections.Load<OpenItemCount, string>("sku-1").Should().Be(new OpenItemCount(1));

        provider.GetRequiredService<ClerkRecorder>().HandledCount.Should().Be(1);
    }

    /// <summary>
    ///     Builds the provider hosting the stock projections and the attributed clerk handler.
    /// </summary>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildProvider()
    {
        return new ServiceCollection()
            .AddSingleton(new ClerkRecorder())
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ =>
                {
                });

                registry.AddEvents(builder =>
                {
                    builder.Register<StockEntryPlaced>();
                    builder.Register<LedgerClerkHandler>();
                });

                registry.AddProjections(projections =>
                {
                    projections.UseInMemoryStorage();
                    projections.RegisterStateless<StockLinesProjection, StockLine, string, StockEntryPlaced>(
                        "warehouse.stock-lines");
                    projections.RegisterStateful<OpenItemsProjection, OpenItemCount, string, StockEntryPlaced>(
                        "warehouse.open-items");
                });

                registry.AddOutbox(builder =>
                {
                    builder.Contracts.Register<StockEntryPlaced>("warehouse.events.stock-entry");

                    builder.UseProcessorOptions(new OutboxProcessorOptions
                    {
                        BatchSize = 10,
                        LeaseOwner = "projection-subscriber-test",
                        Retry = new RetryOptions
                        {
                            MaxAttempts = 5,
                            InitialDelay = TimeSpan.Zero,
                            UseJitter = false
                        }
                    });

                    builder.UseInMemoryStorage();
                    builder.UseInProcessDispatch();
                    builder.EnablePerHandlerDelivery();
                });
            })
            .BuildServiceProvider();
    }

    /// <summary>
    ///     An event observed by the stock projections and the clerk handler.
    /// </summary>
    private sealed record StockEntryPlaced(string Sku) : IEvent;

    /// <summary>
    ///     A read model holding one stock line.
    /// </summary>
    private sealed record StockLine(string Sku);

    /// <summary>
    ///     A read model counting open stock entries.
    /// </summary>
    private sealed record OpenItemCount(int Total);

    /// <summary>
    ///     Counts handled events for the clerk handler.
    /// </summary>
    private sealed class ClerkRecorder
    {
        /// <summary>
        ///     Gets or sets the number of handled events.
        /// </summary>
        public int HandledCount { get; set; }
    }

    /// <summary>
    ///     A projection that declares its subscriber name with the attribute.
    /// </summary>
    [SubscriberName("warehouse.stock-lines")]
    private sealed class StockLinesProjection : IProjection<StockLine, string, StockEntryPlaced>
    {
        /// <inheritdoc />
        public IReadOnlyList<ProjectionWrite<StockLine, string>> Project(StockEntryPlaced message)
        {
            return [new ProjectionWrite<StockLine, string>.InsertIfAbsent(message.Sku, new StockLine(message.Sku))];
        }
    }

    /// <summary>
    ///     A projection that takes its subscriber name from its registration.
    /// </summary>
    private sealed class OpenItemsProjection : IStatefulProjection<OpenItemCount, string, StockEntryPlaced>
    {
        /// <inheritdoc />
        public IReadOnlyList<string> KeysFor(StockEntryPlaced message)
        {
            return [message.Sku];
        }

        /// <inheritdoc />
        public OpenItemCount? Apply(string key, OpenItemCount? current, StockEntryPlaced message)
        {
            return new OpenItemCount((current?.Total ?? 0) + 1);
        }
    }

    /// <summary>
    ///     An ordinary handler that declares its subscriber name with the attribute.
    /// </summary>
    [SubscriberName("ledger.clerk")]
    private sealed class LedgerClerkHandler : IEventHandler<StockEntryPlaced>
    {
        private readonly ClerkRecorder _recorder;

        /// <summary>
        ///     Initializes a new instance of the <see cref="LedgerClerkHandler" /> class.
        /// </summary>
        /// <param name="recorder">The recorder that counts handled events.</param>
        public LedgerClerkHandler(ClerkRecorder recorder)
        {
            _recorder = recorder;
        }

        /// <inheritdoc />
        public Task HandleAsync(StockEntryPlaced message, CancellationToken cancellationToken = default)
        {
            _recorder.HandledCount++;
            return Task.CompletedTask;
        }
    }
}
