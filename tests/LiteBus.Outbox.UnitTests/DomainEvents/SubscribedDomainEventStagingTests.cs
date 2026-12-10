using LiteBus.Events;
using LiteBus.Events.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Storage.InMemory;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Outbox.UnitTests.DomainEvents;

/// <summary>
///     Verifies subscribed domain events stage automatically when the outbox opts into subscribed staging, while
///     unsubscribed events still need an explicit decision under required decisions.
/// </summary>
[Collection("Sequential")]
public sealed class SubscribedDomainEventStagingTests : LiteBusTestBase
{
    /// <summary>
    ///     Verifies a subscribed event stages unchanged without an explicit decision when subscribed staging is on,
    ///     even under required decisions.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public async Task Subscribed_event_should_stage_without_an_explicit_decision()
    {
        var script = new CollectScript();
        script.Events.Add(new SubscribedOrderPlaced { OrderId = Guid.NewGuid() });
        using var provider = BuildProvider(
            script,
            static outbox => outbox.RequireDomainEventDecision().StageSubscribedDomainEvents(),
            static events =>
            {
                events.Register<SubscribedOrderPlaced>();
                events.Register<OrderPlacedReaction>();
            });

        await provider.GetRequiredService<IEventMediator>()
            .PublishAsync(new CollectOrdersTrigger { OrderId = Guid.NewGuid() }).ConfigureAwait(false);

        var manager = provider.GetRequiredService<IOutboxManager>();
        var page = await manager.QueryAsync(
            new OutboxMessageFilter { ContractName = "tests.subscribed.order-placed" },
            new OutboxMessagePageRequest { PageSize = 10 }).ConfigureAwait(false);

        page.Items.Should().HaveCount(1);
    }

    /// <summary>
    ///     Verifies an unsubscribed event still throws before the commit when decisions are required, even when
    ///     subscribed staging is on.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public async Task Unsubscribed_event_should_throw_under_required_decisions()
    {
        var script = new CollectScript();
        script.Events.Add(new UnsubscribedOrderPlaced { OrderId = Guid.NewGuid() });
        using var provider = BuildProvider(
            script,
            static outbox => outbox.RequireDomainEventDecision().StageSubscribedDomainEvents(),
            null);

        var act = () => provider.GetRequiredService<IEventMediator>()
            .PublishAsync(new CollectOrdersTrigger { OrderId = Guid.NewGuid() });

        var outcome = await act.Should().ThrowAsync<MessageFaultException>().ConfigureAwait(false);
        outcome.WithMessage("*UnsubscribedOrderPlaced*RequireDomainEventDecision*");
        outcome.And.Code.Should().Be(DomainEventFaultCodes.UndecidedDomainEvent);

        var manager = provider.GetRequiredService<IOutboxManager>();
        var page = await manager.QueryAsync(
            new OutboxMessageFilter(),
            new OutboxMessagePageRequest { PageSize = 10 }).ConfigureAwait(false);

        page.Items.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies a translator wins over the subscription: a subscribed event with a translator stages the
    ///     translation instead of the event itself.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public async Task Translator_should_win_over_the_subscription()
    {
        var orderId = Guid.NewGuid();
        var script = new CollectScript();
        script.Events.Add(new TranslatedOrderPlaced { OrderId = orderId });
        using var provider = BuildProvider(
            script,
            static outbox => outbox.RequireDomainEventDecision()
                .StageSubscribedDomainEvents()
                .TranslateDomainEvent<TranslatedOrderPlaced>(placed => [new OrderShippedNotice { OrderId = placed.OrderId }]),
            static events =>
            {
                events.Register<TranslatedOrderPlaced>();
                events.Register<TranslatedOrderReaction>();
            });

        await provider.GetRequiredService<IEventMediator>()
            .PublishAsync(new CollectOrdersTrigger { OrderId = Guid.NewGuid() }).ConfigureAwait(false);

        var manager = provider.GetRequiredService<IOutboxManager>();
        var shipped = await manager.QueryAsync(
            new OutboxMessageFilter { ContractName = "tests.subscribed.order-shipped" },
            new OutboxMessagePageRequest { PageSize = 10 }).ConfigureAwait(false);
        var placed = await manager.QueryAsync(
            new OutboxMessageFilter { ContractName = "tests.subscribed.order-translated" },
            new OutboxMessagePageRequest { PageSize = 10 }).ConfigureAwait(false);

        shipped.Items.Should().HaveCount(1);
        placed.Items.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies ignoring a subscribed event fails composition naming the event when subscribed staging is on.
    /// </summary>
    [Fact]
    public void Ignore_and_subscribed_should_fail_composition_naming_the_event()
    {
        var act = () =>
        {
            _ = new ServiceCollection().AddLiteBus(registry =>
            {
                registry.AddMessaging(_ =>
                {
                });

                registry.AddEvents(builder =>
                {
                    builder.Register<SubscribedOrderPlaced>();
                    builder.Register<OrderPlacedReaction>();
                });

                registry.AddOutbox(builder =>
                {
                    builder.Contracts.Register<SubscribedOrderPlaced>("tests.subscribed.order-placed");
                    builder.UseInMemoryStorage();
                    builder.StageCollectedEvents();
                    builder.StageSubscribedDomainEvents();
                    builder.IgnoreDomainEvent<SubscribedOrderPlaced>();
                });
            });
        };

        act.Should().Throw<LiteBusConfigurationException>()
            .WithMessage("*SubscribedOrderPlaced*IgnoreDomainEvent*");
    }

    /// <summary>
    ///     Verifies an ignored event with no handler is still dropped without failing composition when subscribed
    ///     staging is on.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public async Task Ignored_unsubscribed_event_should_be_dropped()
    {
        var script = new CollectScript();
        script.Events.Add(new UnsubscribedOrderPlaced { OrderId = Guid.NewGuid() });
        using var provider = BuildProvider(
            script,
            static outbox => outbox.RequireDomainEventDecision()
                .StageSubscribedDomainEvents()
                .IgnoreDomainEvent<UnsubscribedOrderPlaced>(),
            null);

        await provider.GetRequiredService<IEventMediator>()
            .PublishAsync(new CollectOrdersTrigger { OrderId = Guid.NewGuid() }).ConfigureAwait(false);

        var manager = provider.GetRequiredService<IOutboxManager>();
        var page = await manager.QueryAsync(
            new OutboxMessageFilter(),
            new OutboxMessagePageRequest { PageSize = 10 }).ConfigureAwait(false);

        page.Items.Should().BeEmpty();
    }

    /// <summary>
    ///     Builds a provider that collects scripted domain events during an event mediation.
    /// </summary>
    /// <param name="script">The scripted domain events the handler collects.</param>
    /// <param name="configureOutbox">The outbox configuration callback.</param>
    /// <param name="configureEvents">The optional event registration callback.</param>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildProvider(
        CollectScript script,
        Action<OutboxModuleBuilder> configureOutbox,
        Action<EventModuleBuilder>? configureEvents)
    {
        var services = new ServiceCollection();
        services.AddSingleton(script);
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });

            registry.AddEvents(builder =>
            {
                builder.Register<ScriptedCollector>();
                configureEvents?.Invoke(builder);
            });

            registry.AddOutbox(builder =>
            {
                builder.Contracts.Register<SubscribedOrderPlaced>("tests.subscribed.order-placed");
                builder.Contracts.Register<TranslatedOrderPlaced>("tests.subscribed.order-translated");
                builder.Contracts.Register<OrderShippedNotice>("tests.subscribed.order-shipped");
                builder.Contracts.Register<UnsubscribedOrderPlaced>("tests.subscribed.order-unsubscribed");
                builder.UseInMemoryStorage();
                builder.StageCollectedEvents();
                configureOutbox(builder);
            });
        });
        services.AddTestTransactionalOutbox();

        return services.BuildServiceProvider();
    }

    /// <summary>
    ///     A trigger collected from during subscribed staging tests.
    /// </summary>
    private sealed record CollectOrdersTrigger
    {
        /// <summary>
        ///     Gets the order identifier.
        /// </summary>
        public Guid OrderId { get; init; }
    }

    /// <summary>
    ///     A domain event subscribed by a registered handler.
    /// </summary>
    private sealed record SubscribedOrderPlaced : IEvent
    {
        /// <summary>
        ///     Gets the order identifier.
        /// </summary>
        public Guid OrderId { get; init; }
    }

    /// <summary>
    ///     A domain event with no registered handler and no decision.
    /// </summary>
    private sealed record UnsubscribedOrderPlaced : IEvent
    {
        /// <summary>
        ///     Gets the order identifier.
        /// </summary>
        public Guid OrderId { get; init; }
    }

    /// <summary>
    ///     A subscribed domain event translated before staging.
    /// </summary>
    private sealed record TranslatedOrderPlaced : IEvent
    {
        /// <summary>
        ///     Gets the order identifier.
        /// </summary>
        public Guid OrderId { get; init; }
    }

    /// <summary>
    ///     A published message produced by translation.
    /// </summary>
    private sealed record OrderShippedNotice : IEvent
    {
        /// <summary>
        ///     Gets the order identifier.
        /// </summary>
        public Guid OrderId { get; init; }
    }

    /// <summary>
    ///     Collects the scripted domain events during event handling.
    /// </summary>
    private sealed class ScriptedCollector : IEventHandler<CollectOrdersTrigger>
    {
        /// <summary>
        ///     The mediation-scoped domain event collector.
        /// </summary>
        private readonly IDomainEventCollector _collector;

        /// <summary>
        ///     The scripted domain events to collect.
        /// </summary>
        private readonly CollectScript _script;

        /// <summary>
        ///     Initializes a new instance of the <see cref="ScriptedCollector" /> class.
        /// </summary>
        /// <param name="collector">The mediation-scoped domain event collector.</param>
        /// <param name="script">The scripted domain events to collect.</param>
        public ScriptedCollector(IDomainEventCollector collector, CollectScript script)
        {
            _collector = collector;
            _script = script;
        }

        /// <inheritdoc />
        public Task HandleAsync(CollectOrdersTrigger message, CancellationToken cancellationToken = default)
        {
            _script.ApplyTo(_collector);
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     Subscribes to the subscribed order event without ever publishing it through the mediator.
    /// </summary>
    private sealed class OrderPlacedReaction : IEventHandler<SubscribedOrderPlaced>
    {
        /// <inheritdoc />
        public Task HandleAsync(SubscribedOrderPlaced message, CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     Subscribes to the translated order event without ever publishing it through the mediator.
    /// </summary>
    private sealed class TranslatedOrderReaction : IEventHandler<TranslatedOrderPlaced>
    {
        /// <inheritdoc />
        public Task HandleAsync(TranslatedOrderPlaced message, CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     Holds the domain events one test collects.
    /// </summary>
    private sealed class CollectScript
    {
        /// <summary>
        ///     Gets the domain events to collect.
        /// </summary>
        public List<object> Events { get; } = [];

        /// <summary>
        ///     Collects every scripted domain event.
        /// </summary>
        /// <param name="collector">The mediation-scoped domain event collector.</param>
        public void ApplyTo(IDomainEventCollector collector)
        {
            foreach (var domainEvent in Events)
            {
                collector.Collect(domainEvent);
            }
        }
    }
}
