# Package and Feature Index

This index maps each LiteBus package to its role and the page that explains it. You install only the packages your composition registers, so an Orders service with PostgreSQL inbox storage does not reference Kafka or Marten packages.

Prerequisites: [Getting Started](../getting-started/README.md) for the first composition, and [Hosting, Dependency Injection, and OpenTelemetry](../integrations/hosting-and-di.md) for the host adapters.

## Why and When to Use

You use this index when you choose what to reference for a new service or when a build error names a package you did not expect to need. Each orthogonal concern ships as its own package: inbox and outbox stay separate, each broker stays separate, and each store stays separate. You do not use this index to bundle every adapter into one application, because unused broker and store SDKs then load into that application for no benefit. Add a package when your composition registers its module, and remove it when you remove that registration.

The `LiteBus` package is the documented aggregate entry point. It references the mediation and durable core packages only. It does not reference store, broker, hosting, or testing packages, so you still add those packages by name.

| Required or optional | Failure mode if omitted |
| --- | --- |
| Storage adapter for each enabled inbox or outbox axis | Composition fails at `AddLiteBus` when the processor has no store |
| Dispatch adapter for each enabled processor | Composition fails with `DurableStorageConfigurationException` naming the missing dispatcher |
| Transport module for each broker dispatch or ingress adapter | Composition rejects the missing root transport before any module builds |
| `LiteBus.Analyzers` in handler and durable contract projects | Contract and handler mistakes surface at runtime instead of at build time |

## Mediation

| Package | Use | Documentation |
| --- | --- | --- |
| `LiteBus` | Aggregate reference to mediation and durable core | [Core Mediation](../mediation/README.md) |
| `LiteBus.Messaging` | Pipeline, registry, dispatch scopes, telemetry names | [The Handler Pipeline](../mediation/pipeline.md) |
| `LiteBus.Messaging.Abstractions` | Message, handler, decision, and context contracts | [Core Mediation](../mediation/README.md) |
| `LiteBus.Commands` | Command mediator, batches, nested mediation guard | [Commands](../mediation/commands.md) |
| `LiteBus.Commands.Abstractions` | `ICommand`, handlers, guards, shortcuts | [Commands](../mediation/commands.md) |
| `LiteBus.Queries` | Query and stream query mediation | [Queries and Streaming](../mediation/queries.md) |
| `LiteBus.Queries.Abstractions` | `IQuery`, stream contracts, handlers | [Queries and Streaming](../mediation/queries.md) |
| `LiteBus.Events` | Event publication and handler fan-out | [Events](../mediation/events.md) |
| `LiteBus.Events.Abstractions` | `IEvent`, handler and projection contracts | [Events](../mediation/events.md) |
| `LiteBus.Runtime` | Module runtime, manifest, composition model | [Architecture Overview](architecture.md) |
| `LiteBus.Runtime.Abstractions` | `IModule`, manifest entries, dispatch scope contracts | [Architecture Overview](architecture.md) |
| `LiteBus.Commands.Recurring` | Recurring commands, batches, tenant sweeps, leases | [Recurring Commands](../policies/recurring-commands.md) |
| `LiteBus.Commands.Recurring.Schedules.Cron` | Cron expression schedules for recurring passes | [Recurring Commands](../policies/recurring-commands.md) |

## Durable Core

| Package | Use | Documentation |
| --- | --- | --- |
| `LiteBus.DurableMessaging.Abstractions` | Shared envelope, lease, and metadata contracts | [Durable Messaging](../durable-messaging/README.md) |
| `LiteBus.Inbox` | Accept commands, lease rows, execute handlers | [Durable Inbox](../durable-messaging/inbox.md) |
| `LiteBus.Inbox.Abstractions` | `IInbox`, accept items, store roles | [Durable Inbox](../durable-messaging/inbox.md) |
| `LiteBus.Outbox` | Enqueue events, lease rows, publish or dispatch | [Transactional Outbox](../durable-messaging/outbox.md) |
| `LiteBus.Outbox.Abstractions` | `IOutbox`, enqueue items, store roles | [Transactional Outbox](../durable-messaging/outbox.md) |

## Storage

| Package | Use | Documentation |
| --- | --- | --- |
| `LiteBus.Commands.Recurring.Storage.EntityFrameworkCore` | Recurring leases and occurrences on EF Core | [Recurring Commands](../policies/recurring-commands.md) |
| `LiteBus.Commands.Recurring.Storage.PostgreSql` | Recurring leases and occurrences on PostgreSQL | [Recurring Commands](../policies/recurring-commands.md) |
| `LiteBus.Commands.Recurring.Storage.Sqlite` | Recurring leases and occurrences on SQLite | [Recurring Commands](../policies/recurring-commands.md) |
| `LiteBus.Commands.Storage.EntityFrameworkCore` | Command idempotency claims on EF Core | [Command Idempotency](../policies/idempotency.md) |
| `LiteBus.Commands.Storage.Marten` | Command idempotency claims on Marten | [Command Idempotency](../policies/idempotency.md) |
| `LiteBus.Commands.Storage.PostgreSql` | Command idempotency claims on PostgreSQL | [Command Idempotency](../policies/idempotency.md) |
| `LiteBus.Commands.Storage.Sqlite` | Command idempotency claims on SQLite | [Command Idempotency](../policies/idempotency.md) |
| `LiteBus.Inbox.Storage.EntityFrameworkCore` | Inbox envelopes on EF Core | [Entity Framework Core Storage](../integrations/storage/ef-core.md) |
| `LiteBus.Inbox.Storage.InMemory` | Inbox envelopes in process, for tests | [Storage Adapters](../integrations/storage/README.md) |
| `LiteBus.Inbox.Storage.PostgreSql` | Inbox envelopes on PostgreSQL | [PostgreSQL Storage](../integrations/storage/postgresql.md) |
| `LiteBus.Inbox.Storage.Sqlite` | Inbox envelopes on SQLite | [SQLite Storage](../integrations/storage/sqlite.md) |
| `LiteBus.Outbox.Storage.EntityFrameworkCore` | Outbox envelopes on EF Core | [Entity Framework Core Storage](../integrations/storage/ef-core.md) |
| `LiteBus.Outbox.Storage.InMemory` | Outbox envelopes in process, for tests | [Storage Adapters](../integrations/storage/README.md) |
| `LiteBus.Outbox.Storage.Marten` | Outbox envelopes through Marten on PostgreSQL | [Marten Storage](../integrations/storage/marten.md) |
| `LiteBus.Outbox.Storage.PostgreSql` | Outbox envelopes on PostgreSQL | [PostgreSQL Storage](../integrations/storage/postgresql.md) |
| `LiteBus.Outbox.Storage.Sqlite` | Outbox envelopes on SQLite | [SQLite Storage](../integrations/storage/sqlite.md) |
| `LiteBus.Storage.EntityFrameworkCore` | Shared EF Core store primitives | [Entity Framework Core Storage](../integrations/storage/ef-core.md) |
| `LiteBus.Storage.EntityFrameworkCore.Sqlite` | EF Core SQLite defaults and bridges | [SQLite Storage](../integrations/storage/sqlite.md) |
| `LiteBus.Storage.PostgreSql` | Shared PostgreSQL primitives and holds | [PostgreSQL Storage](../integrations/storage/postgresql.md) |
| `LiteBus.Storage.Sqlite` | Shared SQLite primitives | [SQLite Storage](../integrations/storage/sqlite.md) |
| `LiteBus.Auditing.Storage.EntityFrameworkCore` | Audit records on EF Core | [Auditing](../policies/auditing.md) |
| `LiteBus.Auditing.Storage.Marten` | Audit records on Marten | [Auditing](../policies/auditing.md) |
| `LiteBus.Auditing.Storage.PostgreSql` | Audit records on PostgreSQL | [Auditing](../policies/auditing.md) |
| `LiteBus.Auditing.Storage.Sqlite` | Audit records on SQLite | [Auditing](../policies/auditing.md) |
| `LiteBus.Saga.Storage.EntityFrameworkCore` | Saga state on EF Core | [Sagas](../durable-messaging/sagas.md) |
| `LiteBus.Saga.Storage.Marten` | Saga state on Marten | [Sagas](../durable-messaging/sagas.md) |
| `LiteBus.Saga.Storage.PostgreSql` | Saga state on PostgreSQL | [Sagas](../durable-messaging/sagas.md) |
| `LiteBus.Saga.Storage.Sqlite` | Saga state on SQLite | [Sagas](../durable-messaging/sagas.md) |
| `LiteBus.Projections.Storage.EntityFrameworkCore` | Projection read models on EF Core | [Projections](../policies/projections.md) |
| `LiteBus.Projections.Storage.Marten` | Projection read models on Marten | [Projections](../policies/projections.md) |

## Brokers & Dispatch & Ingress

| Package | Use | Documentation |
| --- | --- | --- |
| `LiteBus.Inbox.Dispatch` | Shared inbox transport dispatch logic | [Durable Inbox](../durable-messaging/inbox.md) |
| `LiteBus.Inbox.Dispatch.Amqp` | Inbox dispatch over AMQP | [RabbitMQ and AMQP Transport](../integrations/transports/rabbitmq-amqp.md) |
| `LiteBus.Inbox.Dispatch.AwsSqs` | Inbox dispatch over Amazon SQS | [Amazon SQS Transport](../integrations/transports/aws-sqs.md) |
| `LiteBus.Inbox.Dispatch.AzureServiceBus` | Inbox dispatch over Azure Service Bus | [Azure Service Bus Transport](../integrations/transports/azure-service-bus.md) |
| `LiteBus.Inbox.Dispatch.InMemory` | Inbox dispatch over the in-memory transport | [In-Memory Transport](../integrations/transports/in-memory.md) |
| `LiteBus.Inbox.Dispatch.InProcess` | Inbox dispatch through `ICommandMediator` | [Durable Inbox](../durable-messaging/inbox.md) |
| `LiteBus.Inbox.Dispatch.Kafka` | Inbox dispatch over Apache Kafka | [Apache Kafka Transport](../integrations/transports/kafka.md) |
| `LiteBus.Inbox.Ingress` | Shared broker-to-inbox acceptance logic | [Durable Inbox](../durable-messaging/inbox.md) |
| `LiteBus.Inbox.Ingress.Amqp` | AMQP broker messages into the inbox | [RabbitMQ and AMQP Transport](../integrations/transports/rabbitmq-amqp.md) |
| `LiteBus.Inbox.Ingress.AwsSqs` | Amazon SQS messages into the inbox | [Amazon SQS Transport](../integrations/transports/aws-sqs.md) |
| `LiteBus.Inbox.Ingress.AzureServiceBus` | Azure Service Bus messages into the inbox | [Azure Service Bus Transport](../integrations/transports/azure-service-bus.md) |
| `LiteBus.Inbox.Ingress.InMemory` | In-memory messages into the inbox | [In-Memory Transport](../integrations/transports/in-memory.md) |
| `LiteBus.Inbox.Ingress.Kafka` | Kafka records into the inbox | [Apache Kafka Transport](../integrations/transports/kafka.md) |
| `LiteBus.Outbox.Dispatch` | Shared outbox transport dispatch logic | [Transactional Outbox](../durable-messaging/outbox.md) |
| `LiteBus.Outbox.Dispatch.Amqp` | Outbox dispatch over AMQP | [RabbitMQ and AMQP Transport](../integrations/transports/rabbitmq-amqp.md) |
| `LiteBus.Outbox.Dispatch.AwsSqs` | Outbox dispatch over Amazon SQS | [Amazon SQS Transport](../integrations/transports/aws-sqs.md) |
| `LiteBus.Outbox.Dispatch.AzureServiceBus` | Outbox dispatch over Azure Service Bus | [Azure Service Bus Transport](../integrations/transports/azure-service-bus.md) |
| `LiteBus.Outbox.Dispatch.InMemory` | Outbox dispatch over the in-memory transport | [In-Memory Transport](../integrations/transports/in-memory.md) |
| `LiteBus.Outbox.Dispatch.InProcess` | Outbox dispatch through `IEventMediator` | [Transactional Outbox](../durable-messaging/outbox.md) |
| `LiteBus.Outbox.Dispatch.Kafka` | Outbox dispatch over Apache Kafka | [Apache Kafka Transport](../integrations/transports/kafka.md) |
| `LiteBus.Transport` | Shared publisher, consumer, and circuit breaker code | [Broker Transports](../integrations/transports/README.md) |
| `LiteBus.Transport.Abstractions` | `ITransportPublisher` and `IMessageConsumer` contracts | [Broker Transports](../integrations/transports/README.md) |
| `LiteBus.Transport.Amqp` | RabbitMQ AMQP publisher and consumer | [RabbitMQ and AMQP Transport](../integrations/transports/rabbitmq-amqp.md) |
| `LiteBus.Transport.AwsSqs` | Amazon SQS publisher and consumer | [Amazon SQS Transport](../integrations/transports/aws-sqs.md) |
| `LiteBus.Transport.AzureServiceBus` | Azure Service Bus publisher and consumer | [Azure Service Bus Transport](../integrations/transports/azure-service-bus.md) |
| `LiteBus.Transport.InMemory` | Channel based in-process publisher and consumer | [In-Memory Transport](../integrations/transports/in-memory.md) |
| `LiteBus.Transport.Kafka` | Kafka publisher and consumer with manual offsets | [Apache Kafka Transport](../integrations/transports/kafka.md) |

## Sagas & Projections & Auditing

| Package | Use | Documentation |
| --- | --- | --- |
| `LiteBus.Saga` | Saga definitions, orchestrator, and correlation | [Sagas](../durable-messaging/sagas.md) |
| `LiteBus.Saga.Abstractions` | Saga state, trigger, and store contracts | [Sagas](../durable-messaging/sagas.md) |
| `LiteBus.Saga.InboxIntegration` | Saga handling from inbox commands | [Sagas](../durable-messaging/sagas.md) |
| `LiteBus.Saga.OutboxIntegration` | Saga handling from outbox events, wakeup scheduling | [Sagas](../durable-messaging/sagas.md) |
| `LiteBus.Projections` | Projection registration and event application | [Projections](../policies/projections.md) |
| `LiteBus.Projections.Abstractions` | Projection handler and write contracts | [Projections](../policies/projections.md) |
| `LiteBus.Auditing` | Audit capture, hash chain, checkpoints, signing | [Auditing](../policies/auditing.md) |
| `LiteBus.Auditing.Abstractions` | Audit declarations, records, chain contracts | [Auditing](../policies/auditing.md) |
| `LiteBus.Auditing.Anchors.AzureBlob` | Publish audit checkpoints to Azure Blob Storage | [Audit Checkpoints and Anchors](../integrations/storage/audit-anchors.md) |
| `LiteBus.Auditing.Anchors.S3` | Publish audit checkpoints to Amazon S3 | [Audit Checkpoints and Anchors](../integrations/storage/audit-anchors.md) |
| `LiteBus.Auditing.Anchors.Timestamping` | Timestamp audit checkpoints with RFC 3161 services | [Audit Checkpoints and Anchors](../integrations/storage/audit-anchors.md) |

## Hosting & ASP.NET Core & OpenTelemetry

| Package | Use | Documentation |
| --- | --- | --- |
| `LiteBus.Extensions.AspNetCore` | HTTP mediation, idempotency key filter, management endpoints | [ASP.NET Core Integration](../integrations/aspnetcore.md) |
| `LiteBus.Extensions.AspNetCore.OpenApi` | OpenAPI metadata for ASP.NET Core surfaces | [ASP.NET Core Integration](../integrations/aspnetcore.md) |
| `LiteBus.Extensions.Diagnostics.HealthChecks` | Health check bridge for diagnostic probes | [Diagnostics, Health Checks, and Telemetry](../operations/diagnostics-and-health.md) |
| `LiteBus.Extensions.Microsoft.DependencyInjection` | Aggregate Microsoft DI registration shell | [Hosting, Dependency Injection, and OpenTelemetry](../integrations/hosting-and-di.md) |
| `LiteBus.Runtime.Extensions.Autofac` | Autofac container adapter for the runtime | [Hosting, Dependency Injection, and OpenTelemetry](../integrations/hosting-and-di.md) |
| `LiteBus.Runtime.Extensions.Autofac.Hosting` | Autofac generic host bridge | [Hosting, Dependency Injection, and OpenTelemetry](../integrations/hosting-and-di.md) |
| `LiteBus.Runtime.Extensions.Hosting` | Manifest to host service mapping contracts | [Hosting, Dependency Injection, and OpenTelemetry](../integrations/hosting-and-di.md) |
| `LiteBus.Runtime.Extensions.Microsoft.DependencyInjection` | Microsoft DI container adapter for the runtime | [Hosting, Dependency Injection, and OpenTelemetry](../integrations/hosting-and-di.md) |
| `LiteBus.Runtime.Extensions.Microsoft.Hosting` | Microsoft generic host bridge and validation helper | [Hosting, Dependency Injection, and OpenTelemetry](../integrations/hosting-and-di.md) |
| `LiteBus.Auditing.Extensions.Autofac` | Auditing registration shell for Autofac | [Auditing](../policies/auditing.md) |
| `LiteBus.Auditing.Extensions.Microsoft.DependencyInjection` | Auditing registration shell for Microsoft DI | [Auditing](../policies/auditing.md) |
| `LiteBus.Auditing.Extensions.OpenTelemetry` | Audit write failure meter registration | [Diagnostics, Health Checks, and Telemetry](../operations/diagnostics-and-health.md) |
| `LiteBus.Commands.Extensions.Autofac` | Commands registration shell for Autofac | [Commands](../mediation/commands.md) |
| `LiteBus.Commands.Extensions.Microsoft.DependencyInjection` | Commands registration shell for Microsoft DI | [Commands](../mediation/commands.md) |
| `LiteBus.Events.Extensions.Autofac` | Events registration shell for Autofac | [Events](../mediation/events.md) |
| `LiteBus.Events.Extensions.Microsoft.DependencyInjection` | Events registration shell for Microsoft DI | [Events](../mediation/events.md) |
| `LiteBus.Inbox.Extensions.OpenTelemetry` | Inbox and ingress meter registration | [Diagnostics, Health Checks, and Telemetry](../operations/diagnostics-and-health.md) |
| `LiteBus.Messaging.Extensions.Autofac` | Messaging registration shell for Autofac | [Core Mediation](../mediation/README.md) |
| `LiteBus.Messaging.Extensions.Microsoft.DependencyInjection` | Messaging registration shell for Microsoft DI | [Core Mediation](../mediation/README.md) |
| `LiteBus.Messaging.Extensions.OpenTelemetry` | Mediation meter and activity source registration | [Diagnostics, Health Checks, and Telemetry](../operations/diagnostics-and-health.md) |
| `LiteBus.Outbox.Extensions.OpenTelemetry` | Outbox meter registration | [Diagnostics, Health Checks, and Telemetry](../operations/diagnostics-and-health.md) |
| `LiteBus.Queries.Extensions.Autofac` | Queries registration shell for Autofac | [Queries and Streaming](../mediation/queries.md) |
| `LiteBus.Queries.Extensions.Microsoft.DependencyInjection` | Queries registration shell for Microsoft DI | [Queries and Streaming](../mediation/queries.md) |
| `LiteBus.Saga.Extensions.OpenTelemetry` | Saga counters and stuck-instance probe | [Diagnostics, Health Checks, and Telemetry](../operations/diagnostics-and-health.md) |
| `LiteBus.Transport.Amqp.Extensions.OpenTelemetry` | Shared transport meter registration for AMQP | [Diagnostics, Health Checks, and Telemetry](../operations/diagnostics-and-health.md) |
| `LiteBus.Transport.Extensions.OpenTelemetry` | Transport meter and activity source registration | [Diagnostics, Health Checks, and Telemetry](../operations/diagnostics-and-health.md) |

## Tooling & Testing

| Package | Use | Documentation |
| --- | --- | --- |
| `LiteBus.Analyzers` | Roslyn rules LB1001 to LB1036, no runtime dependency | [Roslyn Analyzers](analyzers.md) |
| `LiteBus.Storage.Testing` | Shared store contract tests for every provider | [Testing](../testing/README.md) |
| `LiteBus.Testing` | Base testing abstractions | [Testing](../testing/README.md) |
| `LiteBus.Testing.DurableMessaging` | Outbox harness, saga helpers, in-memory wiring | [Testing](../testing/README.md) |
| `LiteBus.Testing.Hosting` | Disable LiteBus host services and wait for idle | [Testing](../testing/README.md) |
| `LiteBus.Testing.Mediation` | Recording mediators and pipeline test harness | [Testing](../testing/README.md) |
| `LiteBus.Testing.Projections` | Projection handler test helpers | [Testing](../testing/README.md) |
| `LiteBus.Testing.Transport` | Transport contract test helpers | [Testing](../testing/README.md) |
| `LiteBus.Transport.Testing` | Broker transport contract tests | [Testing](../testing/README.md) |

## Next

- [Architecture Overview](architecture.md): dependency roles and the module composition graph behind this index.
- [Roslyn Analyzers](analyzers.md): build rules that check handler and contract registration.
- [Limits and Opt-in Boundaries](limits.md): guarantees that hold only after you register the matching package.
