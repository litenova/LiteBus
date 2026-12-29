# Limits and Opt-in Boundaries

LiteBus mediation runs in the calling process and persists nothing by itself. Durability, transport, and concurrency guarantees hold only when you register the matching store, dispatcher, or host for that guarantee.

Prerequisites: [Durable Messaging](../durable-messaging/README.md) for the accept and enqueue contracts behind these boundaries.

## Why and When to Use

You use this page when you rely on a LiteBus guarantee in production and need to know what you must register to get it. Each section names the boundary, the failure you get without the registration, and the adapter or option that removes the boundary. You do not use mediation alone for work that must survive a restart, and you do not assume broker concurrency settings raise the LiteBus ingress handler bound on every adapter.

| Required or optional | Failure mode if omitted |
| --- | --- |
| One store adapter per enabled durable axis | Processor composition fails at `AddLiteBus` |
| One dispatcher per enabled processor | Composition fails with `DurableStorageConfigurationException` |
| One transport module per composition | Registering a second broker transport fails composition |
| Handler-side idempotency for at-least-once delivery | A redelivery executes the handler a second time |

## Mediation Alone Persists Nothing

Handlers execute in the caller process. When the process crashes while a handler runs, that work is lost. `SendAsync`, `QueryAsync`, and `PublishAsync` never write to a durable store.

When a message has to survive a restart, accept commands through `IInbox.AcceptAsync` and enqueue events through `IOutbox.EnqueueAsync`, with one store adapter and one enabled processor per axis. The receipt confirms storage, not a business result. See [Durable Inbox](../durable-messaging/inbox.md) and [Transactional Outbox](../durable-messaging/outbox.md).

## One Transport Module per Composition

One composition hosts one transport module. Registering a second broker transport, for example AMQP plus Kafka, fails composition with an error naming both modules, because publishers register as single bindings and metrics carry one broker identity. See [Architecture Overview](architecture.md) for package roles.

When a host must reach two brokers, run one host process per broker and connect them at the application level.

## Concurrency Bounds Differ per Adapter

`Safety.MaxInFlightMessages` caps concurrent LiteBus ingress delivery handlers per subscription, independently from broker receive settings. The value takes effect on AMQP, where `AmqpConsumer` enforces it through a `SemaphoreSlim`. On Azure Service Bus the enforced bound is the lower of `Safety.MaxInFlightMessages` and `MaxConcurrentCalls`, which defaults to the SDK value of 1, so you raise both values to raise ingress concurrency there. Kafka, Amazon SQS, and in-memory ingress enforce a bound of 1: they run one handler at a time, and raising `Safety.MaxInFlightMessages` for those adapters changes nothing and reports no error. See [RabbitMQ and AMQP Transport](../integrations/transports/rabbitmq-amqp.md), [Azure Service Bus Transport](../integrations/transports/azure-service-bus.md), [Apache Kafka Transport](../integrations/transports/kafka.md), and [Amazon SQS Transport](../integrations/transports/aws-sqs.md) for the per-adapter receive settings.

For an Orders service, set `Safety.MaxInFlightMessages` above 1 only after you confirm the adapter enforces it, and keep handlers idempotent because a higher bound still delivers at least once.

## Saga Duplicate Suppression Covers the Latest Message

The saga store records only the last applied message ID per correlation. When an inbox terminal persist fails after a save, a newer message for the same correlation can advance the row before the failed message retries, and the retry then runs its handler again. Suppression covers the most recently applied message, not every message the correlation has seen. See [Sagas](../durable-messaging/sagas.md).

Handlers with external side effects, such as charging a payment, need their own idempotency on top of this guard. See [Command Idempotency](../policies/idempotency.md).

## Lease Visibility Follows the Database Clock

Stores with a database clock use it for lease visibility checks. `InboxLeaseRequest.Now` and `LeaseRenewalRequest.RequestedExpiresAt` are the fallback for stores without one. Application-to-database clock skew larger than a retry delay changes the retry schedule silently. See [Durable Inbox](../durable-messaging/inbox.md).

Keep host and database clocks synchronized, and keep retry delays larger than the skew you provision for.

## Lease Owner Names Carry a Session Suffix

`ProcessorOptions.LeaseOwner` is a prefix, not the exact recorded name. The processor appends a session suffix that fences instances sharing a configured owner, so a reclaimed row cannot be renewed or completed by a stale processor session. A configured `worker-a` is recorded as `worker-a` followed by a colon and a session value.

Match runbooks and queries on the prefix, not on an exact owner name.

## AMQP Ingress Keys Are Queue-Scoped

Broker ingress deduplicates redeliveries with a broker-scoped key of the form `ingress:{destination}:{brokerMessageId}`. For AMQP, the destination is the queue, so two queues bound to one exchange hold separate keys. See [RabbitMQ and AMQP Transport](../integrations/transports/rabbitmq-amqp.md).

A redelivery that arrives under a different key than its accepted row creates a second row, and both rows execute. Keep handlers idempotent so a duplicate redelivery is harmless.

## Idempotency Claims Are Separate from the Change

The shipped idempotency stores claim the key on their own connection or session, not inside the handler's transaction. A crash between the claim commit and the handler commit leaves the key claimed for work that never happened, and only a mediation that ends inside the process settles its claim. See [Command Idempotency](../policies/idempotency.md).

An unsettled claim blocks its key until the store's claim timeout passes, five minutes by default, after which a new caller takes the claim over. Keep the timeout longer than the slowest mediation that claims through the store, so a live claimant always settles first. Nothing expires an applied key. Purge rows whose repeats stopped being plausible.

## Per-Handler Delivery Trades Rows for Isolated Retry

Under `EnablePerHandlerDelivery`, one enqueue writes one envelope per subscribed handler instead of one envelope per event. A handler added after enqueue never receives those events, because its envelope was never written, and a handler removed before dispatch leaves envelopes with no matching subscriber. Use it only with in-process dispatch. Broker dispatchers publish the full event per envelope, so per-handler envelopes would duplicate broker publication. Composition throws `DurableStorageConfigurationException` when per-handler delivery meets a transport dispatcher unless `AllowPerHandlerDeliveryWithTransportDispatch` acknowledges the duplication. See [Transactional Outbox](../durable-messaging/outbox.md).

## The Unit of Work Commits Only Success

`IUnitOfWork.CommitAsync` runs once per mediation that ended `Succeeded`, and never for a denial, a validation failure, a shortcut answer, a fault, or a cancellation. A shortcut answer reports success without committing, because the main handler never ran and staged nothing. LiteBus never opens or owns the transaction. The application opens it and the commit flushes it. A commit that throws fails the mediation with that exception. See [Unit of Work and Domain Events](../mediation/unit-of-work-and-domain-events.md).

## Recurring Single-Flight Has No Standing Leader

Under `RequireLease`, every pass races for the named lease and the winner varies from pass to pass. A holder whose process dies stops renewing, so its pass blocks the loop until `LeaseDuration` lapses. Size the duration from how quickly a replacement pass must run after a crash. See [Recurring Commands](../policies/recurring-commands.md).

## In-Memory Stores Are Per-Process Doubles

`InMemoryIdempotencyStore` and the in-memory inbox and outbox stores forget everything on restart and share nothing across processes, so two replicas behind a load balancer both apply the same message, for example two fulfillment workers both reserving stock for one order. Use the PostgreSQL, Marten, SQLite, or Entity Framework Core adapters when an idempotency claim must hold across processes on one host, and the PostgreSQL, Entity Framework Core, SQLite, or Marten adapters when durable envelopes must survive a restart. SQLite is a file based store scoped to one host. See [Storage Adapters](../integrations/storage/README.md).

## No Trimming or NativeAOT Guarantee

Assembly scanning (`RegisterFromAssembly`) and open-generic closing use runtime reflection over handler and message types. Reflection-heavy APIs carry trimming annotations, but LiteBus publishes no trim-safe guarantee today.

When trimming matters, register handlers explicitly with `Register<T>` or `Register(typeof(OpenGenericHandler<>))` instead of scanning assemblies, and validate the trimmed application before release.

## Next

- [Durable Messaging](../durable-messaging/README.md): the accept and enqueue contracts behind these boundaries.
- [Sagas](../durable-messaging/sagas.md): correlation and duplicate suppression for long-running order fulfillment.
- [Command Idempotency](../policies/idempotency.md): claim outcomes and store contracts for duplicate delivery.
- [Package and Feature Index](packages.md): the package that supplies each store, dispatcher, and transport.
