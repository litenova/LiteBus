# Runbook, Troubleshooting, and Performance

This runbook gives triage steps for stuck leases, poison messages, dead letters, and processor drains. It also maps common symptoms to causes and fixes, and names the processor settings that govern throughput.

Prerequisites: management routes mapped or processor controls injected. See [Management Endpoints and Message States](management-endpoints.md) for route and state reference.

## Why and When to Use

Durable messaging fails in patterned ways: a crashed worker leaves a valid lease, a poison order exhausts its retries, or a deploy stops hosts with work in flight. Each pattern has a different first action, and replaying before you fix the cause repeats the failure under at-least-once delivery. Use this page during incidents and deploys, and use the symptom table when a build or a mediation throws. For steady-state signal definitions, read the message state tables before you alert.

## Triage Signals

| Signal | Likely cause | First action |
| --- | --- | --- |
| Inbox or outbox depth growing | Processor paused, store down, handler failures | Check processor state, store connectivity, and error fields |
| Rows stuck in `Processing` or `Publishing` | Worker crash, or dispatch exceeding `LeaseDuration` | Verify lease expiry, then drain and replay |
| Health unhealthy | Missing probes or schema drift | List manifest probes and validate schema state |
| Ingress lag | Slow accept with consumer backpressure | Scale consumers, check store latency and prefetch |
| PostgreSQL NOTIFY degraded | Listener connection dropped | Accept poll fallback and check reconnect logs |
| Dead letters appearing | Refusal, missing handler, or exhausted retries | Read `ErrorType` and `LastError` before replay |

Start from the oldest pending row and the newest dead letter for the affected contract, because those two rows separate lag from failure.

## Control the Processor

Processor loops expose pause, resume, and drain through `IInboxProcessorControl` and `IOutboxProcessorControl`. The `State` property reports `Running`, `Paused`, or `Draining` without acquiring the processor gate, and `PauseAsync` waits for the active pass to finish. Pause and resume are idempotent, so repeated calls are safe. `DrainAsync` runs one final pass and then stops leasing, concurrent drains await the same pass, and a drain timeout throws `TimeoutException` for the waiting caller while the processor continues its pass.

```csharp
public sealed class DeployDrain
{
    private readonly IInboxProcessorControl _control;

    public DeployDrain(IInboxProcessorControl control)
    {
        ArgumentNullException.ThrowIfNull(control);
        _control = control;
    }

    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        await _control.DrainAsync(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
    }
}
```

Prefer the HTTP routes from automation and the interfaces from application code, because both report and change the same state.

## Free Stuck Leased Rows

1. Read processor state through `IInboxProcessorControl.State` or the processor state route, because a paused processor explains flat leased counts.
2. Check `LeaseExpiresAt` and `LeaseOwner` on the stuck row, because expired leases are reclaimable on the next poll.
3. Drain the processor through the drain route or `DrainAsync`, then stop the host gracefully.
4. End the worker that holds a still-valid lease, or wait for expiry when you cannot identify it.
5. Fix the root cause, then replay the row from its failed or dead-lettered state.

Confirm idempotency before you replay, because the processor runs at least once and a replayed payment or fulfillment handler must tolerate a second execution.

## Replay Dead Letters

1. Query dead-letter rows through the manager API or the message query route with the dead-lettered status filter.
2. Read `ErrorType` and `LastError`, then fix the handler, registration, or downstream dependency.
3. Post to the requeue-dead-letters route for the axis, which replays every dead-lettered row in pages of 200.
4. Watch attempt counts and error fields during replay, and stop the replay when the same error repeats.
5. Use a new idempotency key only when your application intends to create a new message, and never edit durable rows directly.

## Validate Schema State

Read schema state through `GetSchemaInfoAsync` or the schema route after deploys and migrations, because the result carries the store component name with expected and recorded schema versions. A mismatch means the table drifted from the current component schema, and LiteBus does not mutate an incompatible table. Run the store schema creation step or restore the expected schema, then re-check the schema probe in [Diagnostics, Health Checks, and Telemetry](diagnostics-and-health.md) before you enable the processor.

## Drain Before Deploy

1. Enable maintenance mode at the load balancer to stop new HTTP traffic.
2. Post to the inbox and outbox drain routes, or call `DrainAsync` on both processor controls.
3. Wait until the in-flight count reaches zero through metrics or a status-count query.
4. Stop the application host.
5. Deploy the new version and run schema creation when the release requires it.
6. Start the host, verify health, and confirm processors report `Running`.

## Handle Broker Ingress Failures

Inbox ingress applies its own poison, retry, and dead-letter policy on top of transport deliveries, while raw `IMessageConsumer` hosts settle deliveries through the transport rules:

| Broker | Transient accept failure | Poison or contract failure |
| --- | --- | --- |
| AMQP | Nack with requeue unless shutdown cancelled | Reject without requeue, broker DLX policy applies |
| Kafka | Seek to the failed offset with no commit | Discard commits the offset and skips the record |
| AWS SQS | Change visibility with receive-count backoff | Delete the message when `RequeueOnFailure` is false |
| Azure Service Bus | Abandon the message for redelivery | Dead-letter to the subqueue with the description |
| In-Memory | Re-enqueue on the channel | Release the reservation and drop the delivery |

First check queue depth and consumer state for AMQP, consumer lag per partition for Kafka, `ApproximateAgeOfOldestMessage` and receive counts for SQS, and active versus dead-letter subqueue counts for Azure Service Bus. The in-memory transport reproduces settlement locally only, with no cross-process delivery and no durable redelivery. Kafka commits offsets through accept and discard paths, and only requeue seeks without committing, so pair Kafka ingress with inbox idempotency keys and treat handlers as idempotent. See the broker guides under [Broker Transports](../integrations/transports/README.md).

## Poison Messages

Raw consumers requeue handler exceptions indefinitely unless the handler discards the delivery or the broker dead-letters after its own redelivery limits, because no LiteBus redelivery cap applies at the transport layer. Inbox ingress requeues transient accept failures when `RequeueOnFailure` is true (the default), including storage failures and non-shutdown cancellations, because those describe a transient outage rather than a poison delivery. Contract, configuration, serialization, and poison failures such as unregistered contracts, `InvalidOperationException`, `ArgumentException`, and `JsonException` discard the delivery, and a host-shutdown cancellation discards so the channel close follows broker semantics. When store accept succeeds but broker acknowledgement fails, ingress requeues for redelivery and records `ingress.ack_failed_after_accept`, and the stable broker-scoped idempotency key absorbs the redelivery into the existing row. Use inbox ingress when you need idempotency, store-backed retries, and dead-lettering, and use raw consumers only when your application owns retry caps, poison queues, and idempotent handlers.

## Symptom-to-Exception Reference

| Symptom | Cause | Fix |
| --- | --- | --- |
| `NoHandlerFoundException` | No handler registered for the message type | Register the handler assembly or handler type |
| `MultipleHandlerFoundException` | More than one main handler for a command or query | Remove the duplicate, or use an event for fan-out |
| `LiteBusMessageDeniedException` | A guard refused the message with no refusal mapper | Read `DeniedBy`, then fix the guard condition or register a mapper |
| `LiteBusMessageInvalidException` | A validator reported the message malformed | Read `RejectedBy` and `Failures`, then fix the input |
| `PipelineContractException` | Untyped shortcut on a result message, or two refusal mappers at one specificity | Use the typed shortcut, or keep one mapper per level |
| `UnsupportedOpenGenericHandlerException` | Open generic parameter has nothing to bind to | Bind the result type, or take auxiliary dependencies by constructor |
| Decision did not stop the pipeline | Plain pre-handler, unregistered handler, or decision never returned | Return the decision from a guard, validator, or shortcut contract |
| Error handler swallowed the failure | Error handler logged without rethrowing | Rethrow with `throw;` unless swallowing is intended |
| Event published with no handler run | No handler registered, tags filtered handlers out, or a pre-handler threw | Set `ThrowIfNoHandlerFound` in tests and check handler tags |
| `InvalidOperationException` on processor build | Processor enabled without storage or dispatch | Register the core module, storage, and dispatch first |
| Transactional writer needs an active transaction | Ambient provider required a transaction that was not open | Begin the transaction at unit-of-work start |
| Command with result sent to inbox | Inbox discards handler results on replay, analyzer LB1004 | Store a result-less command and query the outcome separately |
| Audit record missing | Message declares no audited position, no trail registered, or trail faulted | Declare the position, register a trail, read suppressed faults |
| Lease-loss errors after database failover | In-flight lease or persist failed on dropped connections | Wait for passes to complete, then check store connectivity |

A refusal or missing handler wrapped in a dispatcher exception still dead-letters on the first attempt, because the retryable-dispatch filter inspects the inner exception chain, so read the dead-letter error text before you raise retry counts. Lease-loss errors during a snapshot restore, restart, or failover lose no rows, because rows keep their state, leases expire, and later passes re-lease them.

## Performance: Mediation Cost

Handler resolution runs once at startup, when LiteBus analyzes handler and message types and stores one descriptor per message type with pre-filtered handler lists in `MessageRegistry`. Open generic handlers close over matching concrete message types at startup and cache like explicit handlers, so no per-call reflection remains. Handler instances resolve from the dispatch scope when a mediation runs, which keeps startup free of handler construction. Register all handlers during application startup, because the registry is composed once even though runtime registration exists.

Allocations in a LiteBus application mostly sit inside handler code, so profile handlers first. Pass the `CancellationToken` through business logic and check it in long-running loops, so a caller that stops waiting does not leave a payment authorization running:

```csharp
foreach (var line in order.Lines)
{
    cancellationToken.ThrowIfCancellationRequested();
    await _paymentGateway.AuthorizeAsync(line, cancellationToken).ConfigureAwait(false);
}
```

For events with many independent subscribers, `EventExecutionSettings` supports parallel execution across priority groups and within a priority group. Use parallel execution for I/O-bound handlers such as email sends and external payment calls, and avoid it for CPU-bound handlers unless measurements on your hardware show a benefit, because parallel execution makes operation order non-deterministic. See [Events](../mediation/events.md) for the settings.

## Performance: Durable Processor Throughput

Inbox and outbox throughput is governed by processor options rather than mediation cost:

| Option | Default | Effect |
| --- | --- | --- |
| `BatchSize` | 20 | Rows leased per pass, fewer round-trips when larger |
| `LeaseDuration` | 1 minute | Tolerates slow dispatch, delays crash recovery when longer |
| `LeaseHeartbeatInterval` | 15 seconds | Renews active leases, zero disables renewal |
| `DispatcherConcurrency` | 1 | Parallel dispatch workers per processor instance |

Larger batches reduce store round-trips but increase leases held during dispatch and the blast radius when a worker stops mid-pass. Raise `DispatcherConcurrency` for I/O-bound handlers and watch store connection use, because each concurrent handler holds its own handler connections for the dispatch duration. Measure changes with the processor benchmarks in the repository benchmarks project on your target hardware, and profile the application under load to find bottlenecks in handler code before you tune LiteBus settings.

## Size Database Connections

Size the PostgreSQL pool per host from the sum of its holders, not from the driver default:

| Holder | Connections |
| --- | --- |
| Work-signal listener | 1 per axis, held while the processor loop runs |
| Processor pass | Short borrows for lease, heartbeat, and persist |
| Dispatched handlers | Up to `DispatcherConcurrency` per axis |
| Immediate dispatch | Handler-held connections on the mediation path |
| Cleanup loop | One short borrow per retention pass when enabled |

A host running inbox and outbox processors with `DispatcherConcurrency` 4 on each axis holds 2 listener connections plus up to 8 concurrent handler connections at peak, plus request traffic and short operation borrows. Cap each host pool so the sum across hosts stays under the server connection limit, leaving headroom for traffic bursts.

## Collect Escalation Data

Collect LiteBus package versions with the `LiteBusHostManifest` probe list, one sample stuck row with message id, status, lease fields, and `LastError`, processor options with batch size, lease duration, and heartbeat interval, and recent deploy and migration changes before you escalate.

## Next

- [Management Endpoints and Message States](management-endpoints.md) -- query rows, drain processors, and replay dead letters.
- [Diagnostics, Health Checks, and Telemetry](diagnostics-and-health.md) -- read probe results for schema and connectivity failures.
- [Options and Defaults Reference](defaults.md) -- look up the effect of each processor and retry option.
