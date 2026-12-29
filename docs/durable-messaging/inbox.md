# Durable Inbox

The durable inbox stores commands first and executes them later, so accepted work survives a process crash and runs at least once. This page covers acceptance metadata, batch accept, leasing and heartbeats, retries and dead-lettering, cleanup, dispatch modes, broker ingress, and the analyzers that guard inbox registration.

Prerequisites: [Durable Messaging](README.md) for delivery semantics, and [Commands](../mediation/commands.md) for command and handler types.

## Why and When to Use

A payment endpoint accepts a `ProcessPaymentCommand`, returns an acceptance response, and then runs the handler in the caller. A crash between the response and the handler loses the payment with no stored record of the accepted work. The inbox prevents that loss: the endpoint accepts the command into the store, the receipt confirms durable storage, and a processor executes the command later even after a restart.

Use the inbox when accepted work must run after a restart, when execution should wait until a scheduled visibility time, when broker messages enter LiteBus through ingress into a store, or when operators need stored rows to inspect, retry, and replay. Do not use the inbox when the caller needs the handler result in the same response, because only commands without a result may be accepted and the receipt carries no business result. Do not use the inbox for a multi-step correlated workflow by itself; register a saga on the inbox for that case and read [Sagas](sagas.md).

## Register the Inbox

Define the stored commands with a stable contract on each type:

```csharp
[MessageContract("payments.commands.process-payment", 1)]
public sealed record ProcessPaymentCommand(Guid PaymentId, decimal Amount) : ICommand;

public sealed record NotifyCustomerCommand(Guid CustomerId) : ICommand;
```

Register contracts, storage, dispatch, and the processor loop inside one `AddInbox` call:

```csharp
builder.AddInbox(inbox =>
{
    inbox.Contracts.Register<ProcessPaymentCommand>(
        name: "payments.commands.process-payment",
        version: 1);
    inbox.Contracts.Register<NotifyCustomerCommand>(
        name: "payments.commands.notify-customer",
        version: 1);

    inbox.UseInMemoryStorage();
    inbox.UseInProcessDispatch();
    inbox.EnableInboxProcessor(host => host.PollInterval = TimeSpan.FromSeconds(1));
});
```

| Registration | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| Contract per stored type | Required | Accept cannot resolve contract name and version |
| Storage (`Use*Storage`) | Required | Composition fails with no inbox store |
| Dispatcher (`Use*Dispatch`) | Required with the processor | Processor enablement fails at build; LB1014 reports it |
| Processor loop (`EnableInboxProcessor`) | Optional | Rows store but no handler runs until a pass runs |

The attribute declares the contract on the type, and module configuration registers the type with the contract writer. Scan the assembly with `RegisterFromAssembly`, or register explicitly with `Contracts.Register<TMessage>(name, version)` as in the sample. When an attribute and an explicit registration both supply a contract, the name and version must match. Closed generic types work when each closed shape is registered, and open generic contract definitions are rejected.

Storage adapters register through `UseInMemoryStorage`, `UsePostgreSqlStorage`, `UseEntityFrameworkCoreStorage`, and `UseSqliteStorage`. In-memory storage fits tests and single-process runs. PostgreSQL inbox tables use schema version 1. See [Storage Adapters](../integrations/storage/README.md) for adapter packages. When acceptance must commit in the same database transaction as domain writes, use a transactional inbox writer instead of `IInbox`; see [Transactional Writes](transactional-writes.md).

## Accept Commands with Metadata

`IInbox.AcceptAsync` stores a command and returns a receipt. Execution happens later in the inbox processor, so the receipt confirms acceptance and carries no handler result. Build each acceptance with `InboxAcceptItem<TMessage>` and compose the per-message concerns on `InboxAcceptMetadata`:

```csharp
Guid paymentId = Guid.NewGuid();
string correlationId = "checkout-42";

var receipt = await inbox.AcceptAsync(
    InboxAcceptItem<ProcessPaymentCommand>.From(
        new ProcessPaymentCommand(paymentId, 49.00m),
        InboxAcceptMetadata.Immediate with
        {
            Idempotency = new Idempotency.Keyed($"payment:{paymentId}"),
            Trace = new MessageTrace.Correlated(correlationId),
        }),
    cancellationToken).ConfigureAwait(false);
```

| Concern | Variants | Effect |
| --- | --- | --- |
| Identity | `Generated` or `Supplied(id)` | Store-generated id or a caller-owned message id |
| Idempotency | `None` or `Keyed(key)` | Tenant-scoped insert-time deduplication on the key |
| Visibility | `Immediate`, `At(time)`, `After(delay)` | Earliest time the processor may lease the row |
| Trace | `None`, `Correlated(id)`, `Workflow`, `Distributed` | Correlation, causation, and distributed context on the envelope |
| Tenancy | `Unscoped` or `Isolated(tenantId)` | Tenant partition stored on the row |

When the store inserts a row, `receipt.Outcome` is `Accepted`. When a supplied message id or a tenant-scoped idempotency key matches an existing row, the outcome is `AlreadyAccepted` and the store returns the existing row regardless of its status, including `Completed` rows, without running the handler again. Under strict idempotency conflict handling, an identical replay still returns the existing row, and only a conflicting submission that differs in id, contract name and version, payload, idempotency key, correlation, causation, or tenant throws `IdempotencyConflictException`. A supplied id that already exists for another tenant always throws that exception, because supplied ids are global; derive them per tenant or keep them unguessable.

Start from `InboxAcceptMetadata.Immediate` and change one concern at a time with `with`, or use a static factory on `InboxAcceptItem<TMessage>`:

| Factory | Sets |
| --- | --- |
| `From(message)` | Default metadata |
| `From(message, metadata)` | Caller-supplied metadata |
| `ScheduledAt(message, visibleAfter)` | Visibility at an absolute UTC time |
| `ScheduledAfter(message, delay)` | Visibility after a relative delay |
| `WithIdempotency(message, key)` | Keyed idempotency for insert-time deduplication |
| `WithIdentity(message, messageId)` | Caller-supplied message id |
| `WithCorrelation(message, correlationId)` | Correlated trace with a workflow correlation id |
| `WithTenant(message, tenantId)` | Isolated tenant partition |
| `FromAmbient(message)` | Trace stamped from the ambient execution context |

Two module options stamp ambient values without changing accept call sites. `UseAmbientTrace()` copies `MessageTrace.FromAmbient()` onto every accepted envelope whose trace is `None`; an explicit trace always wins, and outside a mediation the result stays `None`. `UseAmbientTenant()` stamps the ambient execution identity tenant onto every envelope that carries `TenantScope.Unscoped`; an explicit isolated tenant always wins.

## Accept a Batch

`AcceptBatchAsync` stores heterogeneous commands in one store round trip. Build each entry with the untyped `InboxAcceptItem`, which carries an explicit runtime type for contract lookup, and read the receipts back in input order:

```csharp
Guid customerId = Guid.NewGuid();

IReadOnlyList<InboxAcceptItem> items =
[
    InboxAcceptItem.From(new ProcessPaymentCommand(paymentId, 49.00m), typeof(ProcessPaymentCommand)),
    InboxAcceptItem.From(new NotifyCustomerCommand(customerId), typeof(NotifyCustomerCommand)),
];

IReadOnlyList<InboxReceipt> receipts = await inbox.AcceptBatchAsync(items, cancellationToken).ConfigureAwait(false);
```

The transactional inbox writers expose the same batch shape, with the batch staged inside the caller transaction. See [Transactional Writes](transactional-writes.md).

## Lease, Heartbeat, and Process Messages

The writer resolves the contract from the message runtime type, serializes the command, and stores an `InboxEnvelope`. The processor then leases due envelopes in batches, dispatches each one through `IInboxDispatcher` inside a per-message scope, and persists the completed, failed, or dead-lettered state through the state writer. One store instance serves the writer, lease, and state-writer roles for a module.

Each lease records `LeaseOwner` and `LeaseGeneration` on the row. Heartbeat renewal extends the lease while a slow handler runs, and terminal persist matches on owner and generation so a stale worker cannot overwrite a newer attempt. `LeaseOwner` defaults to a generated value from machine name, process id, and a random suffix, with a session suffix appended to a configured value. Set `TenantId` on the processor options when a worker should lease only one tenant partition; the default `null` leases every tenant.

`InboxProcessorOptions` carries the shared durable settings, and the processor reads them at creation:

| Option | Default | Role |
| --- | --- | --- |
| `BatchSize` | `20` | Rows leased per pass; must be greater than zero |
| `LeaseDuration` | 1 minute | Lease length before another worker may reclaim the row |
| `DispatcherConcurrency` | `1` | Parallel dispatch workers per pass |
| `LeaseHeartbeatInterval` | 15 seconds | Lease renewal cadence; zero disables renewal |
| `Retry` | `new RetryOptions()` | Retry policy for failed dispatch |
| `LeaseOwner` | Generated | Owner name written on leased rows |
| `TenantId` | `null` | Tenant partition to lease; `null` leases all tenants |
| `HonorShutdownTokenOnPersist` | `false` | Whether terminal persist observes the shutdown token |
| `HookFailurePolicy` | `DeadLetter` | Action when an after-dispatch hook throws after success |

`LeaseHeartbeatInterval` must be at most half of `LeaseDuration`, and processor construction throws `ArgumentOutOfRangeException` otherwise. Larger batches cut store round trips but hold more leases during dispatch. Longer leases tolerate slow handlers but delay recovery after a crash. Keep `DispatcherConcurrency` at `1` when arrival order matters for payment commands that touch the same order.

`EnableInboxProcessor` registers the background loop on the generic host. Its host options control lifecycle and polling only:

| Option | Default | Role |
| --- | --- | --- |
| `Enabled` | `true` | Whether the processor loop runs |
| `PollInterval` | 1 second | Delay between polls after an empty or partial batch |
| `StartupDelay` | Zero | Delay after host start before the first poll |
| `UseAdaptivePolling` | `true` | Skip the poll delay after a full batch |

When heartbeat renewal fails during dispatch, the processor persists a retryable failed outcome instead of leaving the row in a processing state. When shutdown cancels a dispatch, the processor releases the lease through `ReleaseLeaseAsync`: the row returns to `Pending`, or to `Failed` when it already carries an error, with the attempt count decremented and visibility unchanged. Drain runs one final pass with the uncancelled host token, so in-flight messages complete and persist during a drain.

## Retry and Dead-Letter Messages

Configure the retry policy on the processor options. The policy applies to dispatch failures on both durable axes:

```csharp
inbox.UseProcessorOptions(new InboxProcessorOptions
{
    BatchSize = 100,
    LeaseDuration = TimeSpan.FromMinutes(2),
    Retry = new RetryOptions
    {
        MaxAttempts = 12,
        InitialDelay = TimeSpan.FromSeconds(10),
        MaxDelay = TimeSpan.FromMinutes(10),
        Backoff = RetryBackoff.Exponential,
        UseJitter = true
    }
});
```

| Option | Default | Role |
| --- | --- | --- |
| `MaxAttempts` | `5` | Dispatch attempts before the row dead-letters |
| `InitialDelay` | 5 seconds | Delay before the first retry |
| `MaxDelay` | 5 minutes | Cap on calculated delay for `Fixed` and `Exponential` |
| `Backoff` | `Exponential` | `Fixed`, `Exponential`, or `Schedule` |
| `UseJitter` | `true` | Random factor between 0.8 and 1.2 on each delay |

With the defaults, the four retry delays before jitter are 5, 10, 20, and 40 seconds, and jitter scales each value within plus or minus 20 percent while the `MaxDelay` cap still binds. `MaxAttempts` counts dispatch attempts recorded on the leased envelope, and stores increment the attempt count when a row is leased. A failure classified as permanent dead-letters on the first failure. The built-in permanent set covers a missing handler, multiple handlers, a guard denial, and a validation failure, and `RetryOptions.IsPermanentFailure` adds application-classified failures on top of that set.

### Explicit retry schedules

`Fixed` and `Exponential` derive every delay from `InitialDelay` under the `MaxDelay` cap. That derivation cannot express a payment retry window that starts inside a minute and still reaches days. `RetryBackoff.Schedule` takes the ladder directly:

```csharp
Retry = new RetryOptions
{
    MaxAttempts = 8,
    Backoff = RetryBackoff.Schedule,
    Delays =
    [
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(2),
        TimeSpan.FromHours(8),
        TimeSpan.FromDays(1),
        TimeSpan.FromDays(3),
        TimeSpan.FromDays(7)
    ]
}
```

| Rule | Behavior |
| --- | --- |
| Attempt past the ladder end | Repeats the last entry |
| `MaxDelay` with `Schedule` | Does not clamp ladder entries |
| Jitter with `Schedule` | Applies within plus or minus 20 percent of the ladder entry |
| Empty `Delays` with `Schedule` | Refused at composition |
| `Delays` with another backoff | Ignored |

The module validates the ladder at build, so a misconfigured schedule fails at startup instead of at the first payment failure. When a handler succeeds and an after-dispatch hook then throws, the inbox default dead-letters the row; set `HookFailurePolicy = ProcessorHookFailurePolicy.CompleteDespiteHookFailure` when hook persistence must not discard a successful handler run.

### Inspect and replay dead letters

A row moves to `DeadLettered` when the attempt count reaches `MaxAttempts` on failure, or on the first failure the permanent-failure predicate recognizes. Read the row through `IInboxManager.GetMessageAsync` for its status, attempt count, lease history, and `LastError`, page matching rows with `QueryAsync`, and review `GetStatusCountsAsync` for backlog by status. Replay returns rows to `Pending` without rewriting payloads:

```csharp
var manager = host.Services.GetRequiredService<IInboxManager>();

var result = await manager.RequeueAsync([deadLetterId], CancellationToken.None).ConfigureAwait(false);

Console.WriteLine($"Requested {result.Requested}, requeued {result.Requeued}.");

await manager.RequeueDeadLettersAsync(CancellationToken.None).ConfigureAwait(false);
```

`RequeueAsync` reports requested versus requeued counts, so a result below the request count names identifiers that were not in the dead-letter state. `RequeueDeadLettersAsync` requeues every dead-lettered row. Fix the handler failure before replay, because a repaired row completes on the next pass and an unrepaired row dead-letters again after a full retry cycle.

## Clean Up Completed Rows

Completed rows accumulate until a retention purge deletes them. `EnableCleanup` registers a background loop for that purge:

```csharp
inbox.EnableCleanup(cleanup =>
{
    cleanup.Interval = TimeSpan.FromHours(6);
    cleanup.Retention = TimeSpan.FromDays(7);
});
```

| Option | Default | Role |
| --- | --- | --- |
| `Enabled` | `true` | Whether the cleanup loop runs |
| `Interval` | 1 hour | Delay between cleanup passes; must be greater than zero |
| `Retention` | `null` | Age at which completed rows delete; `null` keeps every row |

With `Retention` unset, the loop deletes nothing. `IInboxManager.RunRetentionPurgeAsync` runs the same purge on demand and returns `0` when retention is unset, and `GetRetentionStatusAsync` reports the configured policy and the most recent cleanup outcome. Completion timestamps come from the processor clock, so the retention cutoff compares against the clock that stamped the rows.

## Choose In-Process or Broker Dispatch

Register exactly one dispatcher per inbox module. The dispatcher decides where a leased envelope goes next:

| Extension | Behavior |
| --- | --- |
| `UseInProcessDispatch()` | Deserialize and send through `ICommandMediator` in this process |
| `UseAmqpDispatch(...)` | Publish the leased envelope through the root AMQP transport |
| `UseAzureServiceBusDispatch(...)` | Publish through the root Azure Service Bus transport |
| `UseAwsSqsDispatch(...)` | Publish through the root Amazon SQS transport |
| `UseKafkaDispatch(...)` | Publish through the root Kafka transport |
| `UseInMemoryDispatch(...)` | Publish through the in-memory transport for tests and local pipelines |

In-process dispatch runs each command as a root mediation inside `RootMediationScope`, with the cause set from the envelope correlation and causation identifiers and the envelope id as fallback. The command runs in the envelope tenant restored without the calling principal, its `Parent` is `null`, and nesting rules never evaluate for the dispatched execution. Broker dispatch publishes the leased envelope for remote execution instead, and the receiving side accepts through ingress or a transport consumer.

## Receive Broker Messages Through Ingress

Broker ingress extensions consume deliveries into `IInbox.AcceptAsync`. Register the matching root transport once with `AddAmqpTransport`, `AddAzureServiceBusTransport`, `AddAwsSqsTransport`, or `AddKafkaTransport`, and register ingress on the inbox builder with `UseAmqpIngress`, `UseAzureServiceBusIngress`, `UseAwsSqsIngress`, `UseKafkaIngress`, or `UseInMemoryIngress`. Ingress does not own broker connectivity; the root transport module owns the connection. See [Broker Transports](../integrations/transports/README.md) for connection setup per broker.

Ingress maps the broker delivery identifier to a supplied message identity and a broker-scoped idempotency key in the form `ingress:{destination}:{brokerMessageId}`, so broker redelivery after a successful accept does not create a second inbox row. Non-GUID delivery identifiers also scope the derived identity to the destination, so the same delivery id arriving through two ingress sources maps to two rows when tables are shared. Visibility headers `litebus-visible-after` (absolute ISO-8601) and `litebus-visible-after-delay` (relative delay) apply only when the broker binding is authenticated and `Safety.TrustApplicationHeaders` is `true`, with the relative delay taking precedence when both headers arrive; distrusted messages are visible at once. Application idempotency and tenant headers apply under the same trust setting, and correlation headers are always honored.

Ingress acknowledges the broker delivery after accept completes. When acknowledgement fails after a successful accept, ingress logs `ingress.ack_failed_after_accept` and the broker may redeliver; the ingress idempotency key returns the existing row instead of storing a duplicate. Document both hops in a runbook: ingress accept into the store, then processor dispatch out of the store.

## Analyzers for the Inbox

| Analyzer | Reports | Fix |
| --- | --- | --- |
| LB1004 | `ICommand<TResult>` passed to `AcceptAsync`, `AcceptBatchAsync`, or transactional accept | Accept an `ICommand` without a result, or mediate the command directly |
| LB1007 | Handled durable type lacks `[MessageContract]` and explicit registration | Add `[MessageContract]`, `Contracts.Register`, or `RegisterFromAssembly` |
| LB1014 | Processor enabled without a dispatcher in the same module builder | Register a `Use*Dispatch` extension beside `EnableInboxProcessor` |
| LB1016 | Constructor injects `ITransactionalInboxStore` without a `DbContext` in the same constructor | Add the `DbContext` parameter to that constructor |
| LB1017 | Type declares `[MessageContract]` without explicit registration | Add `Contracts.Register` or `RegisterFromAssembly` in the compilation |

See [Roslyn Analyzers](../reference/analyzers.md) for the full rule inventory and suppression guidance.

## Next

- [Durable Messaging Walkthrough](walkthrough.md) -- run acceptance, leasing, failure, and replay end to end.
- [Transactional Writes](transactional-writes.md) -- accept inside a domain transaction with transactional writers.
- [Sagas](sagas.md) -- track correlated multi-step state on inbox delivery.
- [Management Endpoints and Message States](../operations/management-endpoints.md) -- inspect, requeue, and purge rows over HTTP.
