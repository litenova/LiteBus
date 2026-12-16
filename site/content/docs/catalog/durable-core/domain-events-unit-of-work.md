# Domain Events and Unit of Work Contract

**ID:** `durable-core.domain-events-unit-of-work`
**Maturity:** GA

## Summary

Aggregates record application-owned domain events during business operations. At the transaction boundary, the application drains those events and maps them to integration contracts. It then stages them through `ITransactionalOutbox` before committing domain state.

The guide [Domain Events and Unit of Work](../../reliable-messaging/domain-events-and-unit-of-work.md) describes the collector shape, the transaction boundary steps, the timing choices, the pipeline guidance, and harvesting from tracked aggregates. This page lists the public surface, package mapping, invariants, observability, and test coverage behind that guide.

## What It Does

Aggregates record application-owned domain events during business operations. At the transaction boundary the application drains those events, maps them to integration contracts, and stages them through `ITransactionalOutbox` before committing domain state. Harvesters move events buffered on tracked aggregates into the collector first, and per-event decisions made on `OutboxModuleBuilder` decide how each drained event is translated, staged, ignored, or published in process.

## Mapping

The mapper sets the integration-specific metadata. For example, an order mapping can derive a stable idempotency key from the aggregate identifier and route the contract to `orders.events`:

```csharp
return OutboxEnqueueItem<OrderPlacedIntegrationEvent>.From(
    new OrderPlacedIntegrationEvent { OrderId = placed.OrderId },
    OutboxEnqueueMetadata.Immediate with
    {
        Idempotency = new Idempotency.Keyed($"order-placed:{placed.OrderId:N}"),
        Target = new PublicationTarget.Topic("orders.events")
    });
```

Mapping at this boundary also lets the application copy correlation, causation, and tenant metadata from the command context without adding those concerns to the domain event.

## Domain Event Staging

`OutboxModuleBuilder.StageCollectedEvents()` registers the default scoped `IDomainEventCollector` and a completion handler. The handler drains the collector into `ITransactionalOutbox` when a mediation completes successfully. It runs at `HandlerPriorities.Persistence`, before the application commit at `HandlerPriorities.UnitOfWork`, so staged rows join the unit of work that produced them.

A handler records consequences with `Collect` instead of publishing inline. `Drain` returns every collected event destructively in collection order, so a retried mediation stages only what was collected after the previous drain.

```csharp
registry.AddOutbox(outbox =>
{
    outbox.StageCollectedEvents();
});
```

Staging runs only when the outcome is `MediationOutcome.Succeeded`. A failed mediation stages nothing. The staging handler resolves `ITransactionalOutbox` lazily and only when the drain is non-empty, so mediations that collect nothing never touch it.

The application must register a scoped non-generic `ITransactionalOutbox` (the ambient PostgreSQL provider, the Entity Framework Core interceptor adapter, or the Marten writer). Collecting events without one fails staging with a descriptive error. Entity Framework Core registers the non-generic adapter over `ITransactionalOutbox<TContext>` only when `EnableSaveChangesInterceptor()` is set. When `UseAmbientTrace` is also enabled, staged envelopes stamp ambient trace. When `UseAmbientTenant()` is also enabled, staged envelopes stamp the ambient execution identity tenant onto envelopes whose item tenant is `TenantScope.Unscoped`.

## Harvesting from Tracked Aggregates

Before draining, the staging handler runs every registered `IDomainEventHarvester` against the collector, so domain events buffered on tracked aggregates move into the collector and stage with the same unit of work. Without a registered harvester, only collected events drain. Harvesters run only on `MediationOutcome.Succeeded`; a failed mediation runs no harvester and stages nothing.

Aggregates that implement `IHasDomainEvents` are harvested by default once a storage harvester is registered. Aggregates with their own event storage configure accessor pairs with `OutboxModuleBuilder.HarvestDomainEvents<TAggregate>(Func<TAggregate, IEnumerable<object>> events, Action<TAggregate> clear)`. The `HarvestDomainEvents(Type, Func<object, IEnumerable<object>>, Action<object>)` overload accepts a runtime aggregate type, including open generic definitions such as `typeof(AggregateRoot<>)`, which match through the base-type chain and interfaces. Closed types registered through it behave like the generic overload. `HarvestDomainEventsWhere(Func<Type, bool>, Func<object, IEnumerable<object>>, Action<object>)` registers a predicate-based accessor: exact type matches win first, then the first matching predicate in registration order. A configured accessor wins over the default for its aggregate type, applies to derived types and proxies through the configured base type, and replaces the previous pair when the same aggregate type is registered twice. A harvester collects each entity's events before clearing them, so a failure leaves the buffered events on the entity, and clearing keeps nested mediations safe: a child mediation harvests and clears first, and the parent finds nothing left.

The Marten harvester reads the pending inserts, updates, and deletions of the scoped `IDocumentSession`. A deletion harvests only when it carries a document, as with `session.Delete(entity)`; `DeleteWhere` carries no document, so flows that delete by predicate collect their events on `IDomainEventCollector` by hand. The Entity Framework Core harvester reads the `ChangeTracker` entries of the configured `DbContext` in every state: a loaded aggregate that raises an event without touching a mapped property stays `Unchanged`, and its events still harvest. Each storage builder registers its harvester through its own `HarvestDomainEvents()` method.

## Public Surface

| Surface | Role |
| --- | --- |
| `ITransactionalOutbox` | Stages outbox envelopes through a store bound to the caller's transaction |
| `ITransactionalOutbox<TContext>` | Stages envelopes through an existing EF Core context |
| `IDomainEventCollector` | Scoped per mediation. `Collect` records a domain event, and `Drain` returns every collected event destructively |
| `OutboxModuleBuilder.StageCollectedEvents()` | Registers the collector and the staging completion handler at `HandlerPriorities.Persistence` |
| `OutboxModuleBuilder.StageSubscribedDomainEvents()` | Stages a drained event unchanged when the registry holds a subscribed main handler for it and no translator is registered for it |
| `OutboxModuleBuilder.RegisterTranslatorsFromAssembly(Assembly)` | Registers every concrete `IDomainEventTranslator<TEvent>` in the assembly, skipping abstract classes and open generic definitions |
| `IDomainEventHarvester` | Moves the domain events of tracked entities into the collector through `HarvestInto` |
| `IHasDomainEvents` | Optional entity contract harvested by default: `DomainEvents` plus `ClearDomainEvents` |
| `OutboxModuleBuilder.HarvestDomainEvents<TAggregate>` | Configures the read and clear accessors for one aggregate type with its own event storage |
| `OutboxModuleBuilder.HarvestDomainEvents(Type, ...)` | Configures accessors for a runtime aggregate type, including open generic definitions that match through the base-type chain and interfaces |
| `OutboxModuleBuilder.HarvestDomainEventsWhere(...)` | Configures accessors by type predicate. Exact type matches win first, then the first matching predicate in registration order |
| `OutboxModuleBuilder.TranslateDomainEvent<TEvent>(Func<TEvent, IReadOnlyList<object>>)` | Translates one domain event type into the messages to stage, through a function. One decision per event type: an identical repeat is a no-op, a different decision fails composition naming both |
| `OutboxModuleBuilder.TranslateDomainEvent<TEvent, TTranslator>()` | Translates one domain event type through a translator resolved from the dispatch scope. One decision per event type, with the same conflict rule |
| `OutboxModuleBuilder.IgnoreDomainEvent<TEvent>()` | Drops one domain event type without staging it. Ignoring an event that a handler or projection subscribes to fails composition. One decision per event type, with the same conflict rule |
| `OutboxModuleBuilder.PublishDomainEventInProcess<TEvent>()` | Publishes one domain event type in process through the event mediator after the commit, as a root mediation with a cause. One decision per event type, with the same conflict rule |
| `OutboxModuleBuilder.StageDomainEvent<TEvent>()` | Stages one domain event type unchanged in its collected shape. Counts as decided under `RequireDomainEventDecision()`. One decision per event type, with the same conflict rule |
| `OutboxModuleBuilder.RequireDomainEventDecision()` | Fails staging before the commit when a drained domain event has no registered decision, naming the event type and the missing decision |
| `DomainEventAccessors` | Applies configured accessors with an `IHasDomainEvents` fallback, and clears what it moved |
| `PostgreSqlOutboxModuleBuilder.HarvestDomainEvents()` | Registers the Marten harvester over the scoped `IDocumentSession` pending inserts, updates, and deletions |
| `EfCoreOutboxStorageModuleBuilder.HarvestDomainEvents()` | Registers the harvester over the configured `DbContext` change tracker entries |
| `OutboxEnqueueItem<TEvent>` | Carries one typed integration event and its durable metadata |
| `OutboxEnqueueMetadata` | Defines identity, idempotency, visibility, trace, tenant, and publication target |
| `IEventMediator` | Publishes non-durable in-process events after commit |

## Packages

| Package | Role |
| --- | --- |
| Application domain | Aggregate and domain event types |
| Application layer | Collector, mapper, and unit-of-work orchestration |
| `LiteBus.Outbox.Abstractions` | Transactional writer and enqueue contracts |
| `LiteBus.Outbox.Storage.EntityFrameworkCore` | EF Core transactional staging and change tracker harvesting |
| `LiteBus.Outbox.Storage.Marten` | Marten session harvesting through the PostgreSQL storage builder |
| `LiteBus.Outbox.Storage.PostgreSql` | Bound or ambient PostgreSQL transactional staging |
| `LiteBus.Events` | Optional after-commit in-process mediation |

## Requires

- Register a scoped non-generic `ITransactionalOutbox` for staging, and `StageCollectedEvents()` (with harvester or decision registrations as needed) on the outbox builder.
- Register the contract for each staged integration event type.

## Invariants

- Domain event types remain application-owned.
- The application maps domain events to registered integration contracts before enqueue.
- The outbox row must join the same transaction as the aggregate write when atomicity is required.
- Drained events are cleared once they have been staged in the current unit of work.
- Harvesters run before the drain on success only. Harvested events stage with the same unit of work as collected events.
- A translator wins over a subscription at runtime. Ignoring an event that a handler or projection subscribes to fails composition and names the event.
- A harvester clears the events it moved from each entity, so each event stages once per unit of work.
- A configured accessor wins over the `IHasDomainEvents` default for its aggregate type.
- Outbox publication is asynchronous and at-least-once, so downstream handlers must be idempotent.
- Query handlers do not mutate aggregates, drain events, or enqueue messages.

## Non-Goals

- LiteBus does not harvest from stores without a registered storage harvester. Only the Marten and Entity Framework Core adapters ship one.
- LiteBus does not generate mappings from domain events to integration contracts.
- LiteBus does not provide event sourcing storage.
- LiteBus does not publish to the broker synchronously inside the domain transaction.

## Observability

Domain event collection has no LiteBus meter because it is application-owned. After commit, staged integration events appear in `litebus.outbox.queue.depth`. Successful background publication increments `litebus.outbox.processor.published`. An event that is never drained does not reach either signal, so applications can add a collector-specific counter when this failure mode needs monitoring.

## Test Coverage

### Covered

- `DomainEventOutboxPatternTests.HandleAsync_WithRecordedDomainEvent_ShouldDrainMapAndEnqueueIntegrationEvent` defines an aggregate buffer, an explicit collector, an explicit mapper, a handler, and a bound transactional writer. It verifies the aggregate buffer is cleared and the stored envelope carries the registered contract, the topic, a deterministic idempotency key, and the mapped payload.
- `DomainEventStagingTests.PublishAsync_should_stage_collected_events_on_success` verifies collected events drain into `ITransactionalOutbox` when the mediation succeeds. `PublishAsync_should_stage_nothing_on_failure` verifies a failed mediation stages nothing.
- `DomainEventStagingTests.Staging_should_run_before_the_unit_of_work_band` verifies the staging completion handler runs at `HandlerPriorities.Persistence`, ahead of the application commit.
- `DomainEventHarvestTests.PublishAsync_should_stage_harvested_events_on_success` verifies harvested events stage when the mediation succeeds. `PublishAsync_should_run_every_registered_harvester` verifies every registered harvester runs. `PublishAsync_should_stage_collected_and_harvested_events_together` verifies collected and harvested events stage in one unit of work. `PublishAsync_should_not_run_harvesters_on_failure` verifies a failed mediation runs no harvester.
- `DomainEventHarvestTests.Harvest_should_read_configured_accessors_and_clear_the_aggregate` verifies configured accessors are read and the aggregate is cleared. `Harvest_should_harvest_contract_aggregates_by_default_without_configuration` verifies the `IHasDomainEvents` default. `Harvest_should_prefer_the_configured_accessor_over_the_default_contract` verifies the configured pair wins. `Harvest_should_ignore_entities_without_accessors_or_contract` verifies unknown entities are ignored. `Harvest_should_match_derived_aggregates_through_the_configured_base_type` verifies derived types harvest through the base registration. `HarvestDomainEvents_should_replace_the_accessor_on_repeat_registration` verifies repeat registration replaces the pair.
- `MartenDomainEventHarvestTests` verifies inserted and updated documents stage and clear, through the contract and through configured accessors. `MartenDomainEventHarvestDeletionTests` verifies a deleted document that carries an instance stages and clears, through the contract and through configured accessors, and that a `DeleteWhere` deletion harvests nothing.
- `EfCoreDomainEventHarvestTests` verifies added, modified, unchanged, and deleted entities stage through the contract and through configured accessors.
- `DomainEventStagingTests.PublishAsync_without_collected_events_should_not_require_a_transactional_outbox` verifies an empty drain never touches the outbox. `PublishAsync_with_collected_events_but_no_transactional_outbox_should_throw` verifies collected events without a registered outbox fail with an error naming `StageCollectedEvents`.
- `EfCoreOutboxTransactionalIntegrationTests` verifies aggregate data and outbox rows commit or roll back together through one EF Core context.
- `PostgreSqlOutboxTransactionalIntegrationTests` verifies domain writes and outbox rows share one PostgreSQL transaction.
- `EfCoreOutboxProcessorEndToEndTests` verifies a committed integration event reaches the configured event handler through the outbox processor.

The command pre-handler and post-handler transaction wrapper remains an application composition choice. The atomic EF Core and PostgreSQL tests cover the underlying commit contract.

## Related Documentation

- [Domain Events and Unit of Work](../../reliable-messaging/domain-events-and-unit-of-work.md)
- [Transactional Messaging Writes](../../reliable-messaging/transactional-writes.md)
- [Outbox](../../reliable-messaging/outbox.md)
- [Event Module](../../concepts/events.md)
