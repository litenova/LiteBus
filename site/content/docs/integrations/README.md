# Integrations

LiteBus integrations connect durable storage, broker transports, and host frameworks to one composition. You pick one storage adapter per axis, one dispatch mode, and one broker transport when a broker is needed. This page compares the choices so you can register only the packages your application runs.

Prerequisites: [Durable Messaging](../durable-messaging/README.md) and [Getting Started](../getting-started/README.md).

## Why and When to Use

Choose an integration for the failure you need to survive. A multi-host order service needs leased rows that a second host can take over after a crash, and a single-host fulfillment worker needs a file or process-local store with no server to operate. Pick the adapter that matches that shape, and leave the rest uninstalled. Do not add a broker transport when the same process handles the message, and do not add a second broker SDK when one transport already carries the traffic.

## Storage Adapters

One storage adapter serves one axis. An application that accepts orders on many hosts and dispatches payment events to handlers in the same process uses PostgreSQL for the inbox and EF Core for the outbox without conflict, because each axis registers its own store.

| Adapter | Leasing and transactions | Schema ownership | Supported axes |
| --- | --- | --- | --- |
| PostgreSQL (Npgsql) | Row leases across hosts; ambient Npgsql transaction | LiteBus scripts or your SQL migrations | Inbox, Outbox, Saga, Idempotency, Recurring, Auditing |
| Entity Framework Core | Provider skip-locked leases; DbContext transaction | Your EF migrations | All seven axes |
| SQLite | One writer; serialized claims | LiteBus auto-create or your migrations | All axes except Projections |
| Marten | PostgreSQL leases; Marten session transaction | Marten schema management | Outbox, Saga, Idempotency, Auditing, Projections |
| InMemory | Process-local; no cross-host lease | None; state resets on restart | Tests and single-process runs |

The matrix is split per axis in [Storage Adapters](storage/README.md), with the package name for every cell. Read the [PostgreSQL Storage](storage/postgresql.md) page when LiteBus should own the tables on a shared database, and the [Entity Framework Core Storage](storage/ef-core.md) page when your `DbContext` and migrations already own the database.

## Broker Transports

A broker transport carries envelopes between processes. Storage decides where a row waits; the transport decides how a row reaches another host. You register one transport per composition, and a second transport module fails composition.

| Transport | Use when | Packages | Notes |
| --- | --- | --- | --- |
| RabbitMQ with AMQP | You run RabbitMQ today | `Transport.Amqp`, dispatch and ingress AMQP | One SDK family for publish and consume |
| Apache Kafka | You already operate Kafka topics | `Transport.Kafka`, dispatch and ingress Kafka | Partition and offset semantics differ from queues |
| Amazon SQS | You run on AWS queues | `Transport.AwsSqs`, dispatch and ingress SQS | Managed queue; no broker to operate |
| Azure Service Bus | You run on Azure messaging | `Transport.AzureServiceBus`, dispatch and ingress | Managed topics and subscriptions |
| InMemory | Tests and local runs | `Transport.InMemory`, in-memory dispatch and ingress | No broker; state stays in process |

Per-broker guides live under [Broker Transports](transports/README.md). Reference only the broker packages your deployment uses, because each one pulls its own SDK into the application.

## Dispatch Modes

Dispatch decides how a leased row reaches a handler. The choice is per axis: pick one dispatcher for the inbox and one for the outbox, and register storage before the processor that polls it.

| Mode | Path | Failure behavior | Use when |
| --- | --- | --- | --- |
| In-Process | Processor calls handlers in the same process | Retry and dead-letter on the store row | Hosts that both store and handle (default for most services) |
| Broker | Processor publishes to a broker transport | Retry on the row; broker delivery stays outside the store transaction | A separate worker host handles the message |
| In-Memory | Processor calls handlers with no broker process involved | Same row retry as in-process | Tests and local development |

Register exactly one dispatcher per axis. Module build fails when you enable a processor without a dispatcher, and a second dispatcher for the same axis is a composition error rather than a fallback.

## Registration Order

The order below follows the order payments take in an order service: accept the command, store the row, then handle it. Storage and dispatch register before the processor so every dependency resolves during module build.

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| Contracts and handlers | Required on the axis builder | Stored rows have no contract or no handler to run |
| Storage adapter (`Use*Storage`) | Required per axis | Module build fails; the axis has no store |
| One dispatcher (`UseInProcessDispatch` or broker) | Required per axis | Processor build fails with no dispatcher |
| Processor (`EnableInboxProcessor` / `EnableOutboxProcessor`) | Required for background work | Rows accumulate; only immediate dispatch publishes |

```csharp
var dataSource = NpgsqlDataSource.Create("Host=localhost;Database=orders");

builder.AddInbox(inbox =>
{
    inbox.Contracts.Register<PlaceOrder>("orders.place", 1);
    inbox.UsePostgreSqlStorage(postgres => postgres.UseDataSource(dataSource));
    inbox.UseInProcessDispatch();
    inbox.EnableInboxProcessor(host => host.PollInterval = TimeSpan.FromSeconds(1));
});

builder.AddOutbox(outbox =>
{
    outbox.Contracts.Register<OrderSubmitted>("orders.events.submitted", 1);
    outbox.UsePostgreSqlStorage(postgres => postgres.UseDataSource(dataSource));
    outbox.UseInProcessDispatch();
    outbox.EnableOutboxProcessor(host => host.PollInterval = TimeSpan.FromSeconds(1));
});
```

## ASP.NET Core and Hosting

Host adapters register LiteBus with the generic host, run startup tasks and background processors, and expose health checks and telemetry. Core and storage packages register manifest entries instead of host types, so the same composition runs under any DI container adapter.

- [ASP.NET Core Integration](aspnetcore.md) -- `AddLiteBus`, management endpoints, and health check wiring in a web host.
- [Hosting, Dependency Injection, and OpenTelemetry](hosting-and-di.md) -- manifest entries, container adapters, meters, and activity sources.

## Next

- [Storage Adapters](storage/README.md) -- the axis-by-store matrix and who owns each schema.
- [Broker Transports](transports/README.md) -- the per-broker transport guides.
- [ASP.NET Core Integration](aspnetcore.md) -- register the composition in a web application.
