# Saga

A saga in LiteBus keeps workflow state across correlated durable messages, so a multi-step workflow can load its state before a handler runs and save it after the handler succeeds. This page is a reference for contributors. It gives the package map, the composition recipes, the capability pages, and the test coverage for that feature. Readers using LiteBus start with [the documentation overview](../../index.md).

LiteBus saga support is an Extension tier feature. It loads correlated state before inbox command or outbox event dispatch and saves it after dispatch, through `IProcessorEnvelopeHook` and `ISagaContext`. It also ships a step orchestrator, scheduled wakeups through the outbox, five stores, and an OpenTelemetry surface.

You compose saga registration from one durable axis. Register it through `builder.AddInbox(inbox => inbox.EnableSaga(...))` or `builder.AddOutbox(outbox => outbox.EnableSaga(...))`, never both, because the saga module registers single bindings that a second registration conflicts with. In the saga callback, select exactly one store. There is no public top-level `AddSagaModule(...)` API.

## Lifecycle

Inbox command dispatch:

```text
Accept correlated inbox command
  -> lease inbox envelope
  -> SagaProcessorHook.BeforeDispatchAsync (load state)
  -> SagaProcessorHook.PrepareDispatchScope (attach message scope)
  -> in-process command dispatch
  -> SagaInboxCommandScopePreHandler (nested scope re-attach)
  -> ICommandHandler<TCommand> uses ISagaContext
  -> SagaProcessorHook.AfterDispatchAsync (save, complete, or SaveAndCompleteAsync)
  -> inbox terminal status persistence
```

Outbox event dispatch:

```text
Dispatch outbox event
  -> SagaProcessorHook.BeforeDispatchAsync (load state)
  -> SagaProcessorHook.PrepareDispatchScope (attach message scope)
  -> in-process event dispatch
  -> SagaOutboxEventScopePreHandler (event scope re-attach, wakeup suppression)
  -> IEventHandler<TEvent> uses ISagaContext
  -> SagaProcessorHook.AfterDispatchAsync (save, complete, or SaveAndCompleteAsync)
  -> outbox terminal status persistence
```

## Package Map

| Package | Role | Why it exists |
| --- | --- | --- |
| `LiteBus.DurableMessaging.Abstractions` | Durable contracts | Hook contract (`IProcessorEnvelopeHook`, `IProcessorEnvelope`) shared by inbox and outbox processors |
| `LiteBus.Saga.Abstractions` | Durable contracts | Saga contracts (`ISagaStore`, `ISagaContext`, `ISagaScheduler`, orchestration contracts, filters) |
| `LiteBus.Saga` | Core implementation | Saga runtime, nested builder, in-memory store, step orchestrator runner, telemetry source and meter with the lifecycle recorder |
| `LiteBus.Saga.InboxIntegration` | Feature bridge | Inbox builder entry point (`EnableSaga`) and command pre-handler module |
| `LiteBus.Saga.OutboxIntegration` | Feature bridge | Outbox builder entry point (`EnableSaga`), scheduler, and event pre-handler module |
| `LiteBus.Saga.Storage.Sqlite` | Technology adapter | SQLite `ISagaStore`, schema bootstrap, upgrade, and schema probe |
| `LiteBus.Saga.Storage.PostgreSql` | Technology adapter | PostgreSQL `ISagaStore`, schema scripts, startup initializer |
| `LiteBus.Saga.Storage.EntityFrameworkCore` | Technology adapter | EF Core `ISagaStore` over an application `DbContext` |
| `LiteBus.Saga.Storage.Marten` | Technology adapter | Marten document-store `ISagaStore` |
| `LiteBus.Saga.Extensions.OpenTelemetry` | Host adapter | Pipeline subscription to the saga source and meter, and the stuck-instance diagnostic probe |
| `LiteBus.Testing.DurableMessaging` | Consumer tooling | `SagaOrchestratorTestHost` for deterministic orchestrator tests |

## Typical Composition Recipe

```csharp
services.AddLiteBus(builder =>
{
    builder.AddMessaging(_ => { });
    builder.AddCommands(commands => commands.RegisterFromAssembly(typeof(AdvanceOrderSagaCommand).Assembly));
    builder.AddInbox(inbox =>
    {
        inbox.Contracts.Register<AdvanceOrderSagaCommand>("orders.saga.advance");
        inbox.UseInMemoryStorage();
        inbox.UseInProcessDispatch();
        inbox.EnableSaga(saga =>
        {
            saga.MapState<OrderSagaState>("orders.saga.advance");
            saga.UseInMemoryStorage();
        });
    });
});
```

An orchestrator needs the outbox entry point instead, because it schedules wakeups:

```csharp
builder.AddOutbox(outbox =>
{
    outbox.Contracts.Register<ErasureTrigger>("workspace.erasure.requested");
    outbox.UseInMemoryStorage();
    outbox.UseInProcessDispatch();
    outbox.EnableSaga(saga =>
    {
        saga.AddOrchestrator<WorkspaceErasureOrchestrator, ErasureState, ErasureTrigger>();
        saga.UseInMemoryStorage();
    });
});
```

## Capability Pages

| ID | Page |
| --- | --- |
| `saga.processor-hook` | [processor-hook](processor-hook.md) |
| `saga.handler-context` | [handler-context](handler-context.md) |
| `saga.state-registration` | [state-registration](state-registration.md) |
| `saga.inbox-integration` | [inbox-integration](inbox-integration.md) |
| `saga.outbox-integration` | [outbox-integration](outbox-integration.md) |
| `saga.inbox-command-scope` | [inbox-command-scope](inbox-command-scope.md) |
| `saga.correlation-and-tenancy` | [correlation-and-tenancy](correlation-and-tenancy.md) |
| `saga.store` | [store](store.md) |
| `saga.in-memory-store` | [in-memory-store](in-memory-store.md) |
| `saga.sqlite-storage` | [sqlite-storage](sqlite-storage.md) |
| `saga.postgresql-storage` | [postgresql-storage](postgresql-storage.md) |
| `saga.ef-core-storage` | [entity-framework-core-storage](entity-framework-core-storage.md) |
| `saga.marten-storage` | [marten-storage](marten-storage.md) |
| `saga.optimistic-concurrency` | [optimistic-concurrency](optimistic-concurrency.md) |
| `saga.orchestrator` | [orchestrator](orchestrator.md) |
| `saga.opentelemetry` | [opentelemetry](opentelemetry.md) |
| `saga.testing` | [testing](testing.md) |

## Test Executor Summary

| Test executor | Project and path | Coverage focus |
| --- | --- | --- |
| Unit | `tests/LiteBus.Storage.UnitTests/Saga/` | Hook phases, business-key correlation, scope isolation, registry resolution, in-memory store, optimistic concurrency, query, purge, orchestrator passes, orchestrator telemetry, and schema bootstrap |
| Unit | `tests/LiteBus.Outbox.UnitTests/Saga/` | Outbox event sagas, delayed wakeups, supersede, cancel, completed-saga suppression, and orchestrator trigger and wakeup dispatch |
| Unit | `tests/LiteBus.Extensions.UnitTests/Saga/` | Telemetry instrument names and tags, and the stuck-instance probe |
| Integration | `tests/LiteBus.Storage.IntegrationTests/Sqlite/Saga/` | SQLite store contract, WAL concurrency, and version 1 to version 2 upgrade |
| Integration | `tests/LiteBus.Storage.IntegrationTests/PostgreSql/` | End-to-end inbox with saga on PostgreSQL, orchestration depth, optimistic concurrency, and schema upgrade |
| Integration | `tests/LiteBus.Storage.IntegrationTests/EntityFrameworkCore/Saga/` | EF Core round trip, concurrency, and ambient transaction join |
| Integration | `tests/LiteBus.Storage.IntegrationTests/Marten/` | Marten tenant isolation, query, purge, and concurrent completion |
| Composition smoke | `tests/LiteBus.Runtime.UnitTests/Runtime/Composition/` | Composition wiring for `EnableSaga` and correlated state persistence |

## References

- [Architecture](../../architecture/README.md)
- [Dependency graph](../../architecture/dependency-graph.md)
- [Reliable Messaging](../../reliable-messaging/saga.md)
- [Roadmap](../../roadmap/README.md)
- [Cookbook and scenarios](../../getting-started/cookbook.md)
