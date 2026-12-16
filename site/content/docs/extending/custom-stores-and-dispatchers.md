# Custom Stores and Dispatchers

The inbox and outbox modules define storage as narrow interfaces and ship PostgreSQL, SQLite, EF Core, and in-memory implementations, with Marten transactional storage for the outbox. The saga module defines its store the same way and ships PostgreSQL, SQLite, EF Core, Marten, and in-memory implementations. When you need a different database, or want the outbox to publish to a message broker instead of in-process handlers, you implement these roles yourself. Read [Reliable Messaging](../reliable-messaging/README.md) first.

## Custom Stores and Transactional Writes

You do not reimplement contract resolution or serialization. Implement the store roles. Let callers use `IInboxEnvelopeFactory` / `IOutboxEnvelopeFactory` with `StoreBoundTransactionalInbox` / `StoreBoundTransactionalOutbox`, or expose `ITransactionalInboxStore` / `ITransactionalOutboxStore` that writes inside the caller's transaction without committing independently.

Participation patterns and registration examples are on [Transactional messaging writes](../reliable-messaging/transactional-writes.md).

## Role Separation

Acceptance code, the leasing processor, and result recording are separated so callers depend on minimal surfaces. A single class may implement all roles against one table, which is what built-in stores do.

## Inbox Store Roles

| Role | Used by | Responsibility |
| --- | --- | --- |
| `IInboxStore` | `IInbox.AcceptAsync` | Append a pending inbox envelope. On duplicate idempotency key, return the existing row. |
| `IInboxLeaseStore` | `PipelinedInboxProcessor` | Atomically claim due envelopes for one worker. |
| `IInboxStateWriter` | `PipelinedInboxProcessor` | `PersistAsync` terminal outcomes (completed, retry, dead-letter). |

The writer receives envelopes with identifier, contract name and version, payload, visibility, idempotency key, and tracing metadata already assigned. Write inside the caller's transaction boundary when one exists.

## Outbox Store Roles

| Role | Used by | Responsibility |
| --- | --- | --- |
| `IOutboxStore` | `IOutbox.EnqueueAsync` | Append a pending outbox envelope. |
| `IOutboxLeaseStore` | `PipelinedOutboxProcessor` | Atomically claim due messages. |
| `IOutboxStateWriter` | `PipelinedOutboxProcessor` | `PersistAsync` published, retry, or dead-letter state. |

## Saga Store Roles

| Role | Used by | Responsibility |
| --- | --- | --- |
| `ISagaStore` | Saga orchestrator | Persist saga state keyed by correlation with optimistic concurrency: load state, save state, save and complete, complete, query, and purge. |

Built-in saga stores register through `UseInMemoryStorage()` on `SagaModuleBuilder` and through the PostgreSQL, SQLite, EF Core, and Marten saga storage adapters selected inside `EnableSaga(...)`. A custom store implements `ISagaStore` and registers that implementation in place of a built-in adapter.

## Dispatchers

```csharp
public interface IInboxDispatcher
{
    Task DispatchAsync(InboxEnvelope envelope, CancellationToken cancellationToken = default);
}

public interface IOutboxDispatcher
{
    Task DispatchAsync(OutboxEnvelope message, CancellationToken cancellationToken = default);
    Task DispatchAsync(OutboxEnvelope message, OutboxDispatchKind kind, CancellationToken cancellationToken = default);
}
```

The delivery-kind overload names the path that started the dispatch. The default implementation delegates to the single-argument overload, so transport dispatchers and test fakes keep their behavior. The in-process dispatcher overrides it to stamp the kind into the reaction dispatch context, which immediate dispatch relies on.

Register built-in dispatchers through nested `Use*` extensions:

| Path | In-process | External broker |
| --- | --- | --- |
| Inbox | `UseInProcessDispatch()`: `LiteBus.Inbox.Dispatch.InProcess` | Root `AddAmqpTransport(...)` plus `UseAmqpDispatch(...)`: `LiteBus.Inbox.Dispatch.Amqp`; root `AddKafkaTransport(...)` plus `UseKafkaDispatch(...)`: `LiteBus.Inbox.Dispatch.Kafka`; root `AddAzureServiceBusTransport(...)` plus `UseAzureServiceBusDispatch(...)`: `LiteBus.Inbox.Dispatch.AzureServiceBus`; root `AddAwsSqsTransport(...)` plus `UseAwsSqsDispatch(...)`: `LiteBus.Inbox.Dispatch.AwsSqs`; root `AddInMemoryTransport()` plus `UseInMemoryDispatch(...)`: `LiteBus.Inbox.Dispatch.InMemory` |
| Outbox | `UseInProcessDispatch()`: `LiteBus.Outbox.Dispatch.InProcess` | Root `AddAmqpTransport(...)` plus `UseAmqpDispatch(...)`: `LiteBus.Outbox.Dispatch.Amqp`; root `AddKafkaTransport(...)` plus `UseKafkaDispatch(...)`: `LiteBus.Outbox.Dispatch.Kafka`; root `AddAzureServiceBusTransport(...)` plus `UseAzureServiceBusDispatch(...)`: `LiteBus.Outbox.Dispatch.AzureServiceBus`; root `AddAwsSqsTransport(...)` plus `UseAwsSqsDispatch(...)`: `LiteBus.Outbox.Dispatch.AwsSqs`; root `AddInMemoryTransport()` plus `UseInMemoryDispatch(...)`: `LiteBus.Outbox.Dispatch.InMemory` |

Throw when dispatch fails. The processor records retry or dead-letter state from the exception.

## Registering Custom Implementations

Register store roles and dispatchers in DI, then reference them from custom module code or replace built-in registrations:

```csharp
builder.AddInbox(inbox =>
{
    inbox.Contracts.Register<MyCommand>("my.command", 1);
    // custom store modules register IInboxStore / IInboxLeaseStore / IInboxStateWriter
    inbox.UseInProcessDispatch();
    inbox.EnableInboxProcessor();
});
```

## Implementation Guarantees

- **Idempotent append** means a repeated idempotency key returns the existing row.
- **Atomic lease** means two workers never hold the same row at once.
- **Reclaimable expiry** means expired leases become claimable again.
- **Generation fencing** increments a monotonic generation on every acquisition. Renewal and terminal persistence require the owner plus the generation.
- **Lease release** implements `ILeaseRenewable.ReleaseLeaseAsync`: it returns the row to `Pending` (or `Failed` when it already carries an error) with the lease cleared, `AttemptCount` decremented, and visibility unchanged. The default returns `false`, in which case a shutdown or drain still spends an attempt.
- **Authoritative clock** means relational implementations calculate eligibility and expiry from database time, not the caller's wall clock. When an explicit non-`System` `TimeProvider` is supplied, such as a fake clock in tests, relational inbox and outbox stores use that provider for visibility, expiry, and renewal.
- **Terminal persistence** returns explicit outcomes from `PersistAsync` when the lease is lost (see `PersistResult`).

## Next

Read [Hosted services](../architecture/hosted-services.md) and [Troubleshooting](../operations/troubleshooting.md).
