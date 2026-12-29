# Glossary

LiteBus documentation uses a fixed vocabulary, and each term on this page names exactly one concept. Use these definitions when documentation, an XML comment, and a type name appear to disagree.

Prerequisites: [Core Mediation](../mediation/README.md) for the mediator contracts behind the pipeline terms.

## Why and When to Use

You use this page when a term in a diagnostic, a dashboard, or another page does not match the meaning you expected. Each entry links to the page that explains the concept in depth. You do not need this page before you write your first handler; return here when a word such as refusal, hold, or projection carries more precision than its everyday meaning.

For an Orders example, a denied `ApproveRefundCommand` guard, an answered idempotency shortcut, and a held saga step are three different outcomes with three different names in LiteBus, and the tables below keep them apart.

## Core Concepts

| Term | Definition |
| --- | --- |
| Mediator | The command, query, and event mediation layer that routes a message to its handlers. Handlers execute in the caller's process. LiteBus exposes typed mediators (`ICommandMediator`, `IQueryMediator`, `IEventMediator`) over a shared `IMessageMediator`. See [Architecture Overview](architecture.md). |
| Command | A message expressing an intention to change state. It resolves to exactly one main handler. See [Commands](../mediation/commands.md). |
| Query | A message that reads state and returns a result. It resolves to exactly one main handler. See [Queries and Streaming](../mediation/queries.md). |
| Event | A message reporting a fact. It broadcasts to every matching handler, or none. See [Events](../mediation/events.md). |
| Handler | A class that processes a message. The single class that does the work is the main handler. |
| Direct Mediation | Mediating a custom message through `IMessageMediator.MediateAsync` or `TryMediateAsync` instead of a typed axis mediator. Direct mediation covers read-only and stream messages such as a currency rate lookup handled by `IAsyncMessageHandler<TMessage, TResult>`. See [Direct Message Mediation](../mediation/direct-mediation.md). |
| Refusal | The category holding Denied and Invalid, and the only two outcomes it can hold. A refusal is never a `MediationOutcome` member. See [Decisions and Refusals](../mediation/decisions-and-refusals.md). |

## Pipeline

| Term | Definition |
| --- | --- |
| Pipeline | The pre stage, main handler, post-handlers, error-handlers, and completion handlers for one message. See [The Handler Pipeline](../mediation/pipeline.md). |
| Pre stage | The whole phase before the main handler. It holds four roles: guard, validator, shortcut, and pre-handler. The `PreStage` enum names those roles. |
| Guard | A guard decides whether the message is permitted to proceed. It returns `Verdict`. |
| Validator | A validator decides whether the message is well-formed. It returns `Validity`. |
| Shortcut | A shortcut decides whether the answer is already known. It returns `Shortcut` or `Shortcut<TResult>`. |
| Pre-handler | The fourth pre-stage role. It prepares a message that is going to be handled, and it cannot end the pipeline by returning. |
| Main handler | The class that does the work. There is one for a command or query, and zero to many for an event. |
| Post-handler | A post-handler runs after the main handler succeeds. |
| Error-handler | An error-handler runs when a stage throws a recoverable exception. |
| Completion handler | A completion handler runs once at the end of every mediation, on every path, and observes how it ended. |
| Refusal mapper | A refusal mapper is not a stage. It turns a denial or a validation failure into the result the caller receives, in place of raising. |
| Execution context | Ambient per-mediation state (`AsyncLocal`). See [Execution Context and Identity](../mediation/execution-context.md). |
| Execution Identity | The calling principal and tenant resolved for one mediation, exposed as `IExecutionContext.Identity`. The mediator reads it from mediation settings, an enclosing mediation, the registered `IExecutionIdentityProvider`, and finally `ExecutionIdentity.Anonymous`. See [Execution Context and Identity](../mediation/execution-context.md). |
| Context Loader | A loader that supplies `IMessageContext<TContext>` data for a handler or an enriched projection. A loader matches a `(TMessage, TContext)` pair through `IMessageContextLoader<TMessage, TContext>` by direct, base-type, marker-interface, or open-generic assignment, and analyzers LB1033 and LB1034 report a missing or duplicate loader. See [The Handler Pipeline](../mediation/pipeline.md). |
| Hold | A declarative pipeline hold stated by `HoldDeclaration` and acquired through the `IHoldProvider` port before the handler runs, then released after the unit of work. Holds order shared and exclusive access to a resource such as one order's payment row across concurrent commands. See [Concurrency Holds](../policies/holds.md). |

## Pipeline Vocabulary

These words each name exactly one thing, and nothing else in LiteBus is called by them.

| Word | Means | Do not write |
| --- | --- | --- |
| **Denied** | A guard refused the message. `Verdict.Deny`, `MediationOutcome.Denied`, `AuditOutcome.Denied`, `LiteBusMessageDeniedException`. | rejected, refused (on its own) |
| **Invalid** | A validator found the message malformed. `Validity.Invalid`, `MediationOutcome.Invalid`, `AuditOutcome.Invalid`, `LiteBusMessageInvalidException`. | denied, rejected, failed |
| **Answered** | A shortcut supplied the result, so the main handler never ran. `Shortcut.Answer`, `MediationOutcome.Answered`, recorded as `AuditOutcome.Succeeded`. | short-circuited, skipped, cancelled |
| **Failed** | An exception escaped the pipeline. `MediationOutcome.Failed`. | denied, invalid |
| **Canceled** | The caller cancellation token fired. `MediationOutcome.Canceled`, spelled with one `l` to match `OperationCanceledException`. | aborted, stopped |
| **Refusal** | The **category** holding Denied and Invalid, and the only two things it can hold. `Refusal.Denied`, `Refusal.Invalid`, `PipelineDecision.IsRefusal`, `IMessageRefusalMapper`. | (never as a synonym for Denied) |
| **Decision** | What a pre-stage handler returns, normalized to `PipelineDecision`. `PipelineDecision.Continue` lets the pipeline continue. | stop, directive, abort |
| **Reason** | The reason a decision stopped the message, written for a person. `Verdict.Deny(reason)`, `Shortcut.Answer(reason)`, `MessageCompletionContext.Reason`, `AuditRecord.Reason`. | code, message, error |
| **Code** | The machine-readable half of the same decision, meaning the same thing on every shape that carries one: `Verdict`, `Shortcut`, `PipelineDecision`, `Refusal`, `MessageCompletionContext`, `MediationResult`, and `MediationDecision`. Switch on the code rather than matching the reason. | reason, key, error code (on its own) |
| **Evaluate** | Ask what the decision stages would say, without performing the message. `ICommandMediator.EvaluateAsync`, `MediationDecision`. Only guards and validators run. | dry run, check, authorize |
| **Actor** | The person or system that performed an audited action. `AuditActor`, `AuditRecord.Actor`, `IAuditActorResolver`, `IAuditScope.WithActor`. | user, principal, subject, initiator |

A refusal is never an outcome, because `MediationOutcome` has no `Refused` member. Ask `IsRefusal` when you mean denied or invalid, and switch on `Outcome` when you mean one of them. Answering is not denying: a shortcut that skips work an idempotent command already applied has denied nothing, so an audit trail records it as a success.

## Auditing

| Term | Definition |
| --- | --- |
| Audit declaration | The constant half of an audit record, stated on the message with `[Audited]`, `[AuditExempt]`, or an `IAuditDefinition<TMessage>`. See [Auditing](../policies/auditing.md). |
| Audit exemption | A recorded decision that a message is deliberately not audited, carrying the rationale. It is not the same as a message nobody considered, which analyzer LB1018 reports. |
| Audit scope | The variable half of a record, which the handler pushes through `IAuditScope` while it runs. |
| Audit actor | The person or system that performed the action, resolved by an `IAuditActorResolver` at the completion stage so a denied message is attributed too. A null actor means nothing established one, which is a distinct answer from `AuditActor.System`. |
| Audit trail | The sink for finished records (`IAuditTrail`). LiteBus decides when a record is produced and what it holds. Where it is written is your decision. |
| Hash-Chained Audit Trail | An audit trail in which captured records join a tamper-evident hash chain under `UseHashChain`, with signed checkpoints cut per segment and published through checkpoint publishers. Verification reports chain breaks for hash, count, signature, and checkpoint coverage mismatches. See [Hash-Chained Audit Storage](../policies/audit-hash-chain.md). |
| Audit selector | A projection from the message that supplies an audit target or reason when the handler pushed none through `IAuditScope`. See [Auditing](../policies/auditing.md). |
| Authorization declaration | A message's stated authorization position, either authorized under a policy or deliberately exempt with a rationale, enforced by an `AuthorizationGuard<TMessage>`. See [Authorization](../policies/authorization.md). |

## Unit of Work, Idempotency, and Delivery

| Term | Definition |
| --- | --- |
| Unit of work | The application's commit boundary (`IUnitOfWork.CommitAsync`), called once after a successful mediation from a completion handler at `HandlerPriorities.UnitOfWork`. LiteBus decides when it runs. The application owns the transaction. See [Unit of Work and Domain Events](../mediation/unit-of-work-and-domain-events.md). |
| Fault refusal | A fault a stage raised that an `IFaultRefusalClassifier` recognized, so the mediation ends as a denial or an invalid result instead of a failure. See [Decisions and Refusals](../mediation/decisions-and-refusals.md). |
| Per-handler delivery | Outbox opt-in (`EnablePerHandlerDelivery`) that writes one envelope per subscribed handler, so each reaction retries, dead-letters, and replays alone. See [Transactional Outbox](../durable-messaging/outbox.md). |
| Claim timeout | How long an unsettled idempotency claim blocks its key before a new caller takes it over. The default is five minutes on each shipped idempotency store. See [Command Idempotency](../policies/idempotency.md). |
| Request fingerprint | Content projection stored with an idempotency claim. A repeat with a different fingerprint is denied with `idempotency.fingerprint-mismatch` instead of being answered. See [Command Idempotency](../policies/idempotency.md). |
| Idempotency claim | An atomic insert of a command's key into an `IIdempotencyStore`. The store answers `Granted`, with a claim token fencing the grant, or `AlreadyCompleted`, `InFlight`, or `FingerprintMismatch`. See [Command Idempotency](../policies/idempotency.md). |
| Ambient trace | Trace stamped from the ambient execution context onto a durable envelope under `UseAmbientTrace()` when the item carries no explicit trace. See [Durable Inbox](../durable-messaging/inbox.md). |
| Shortcut denial | A refusal returned from the shortcut stage (`Shortcut.Deny`) when only that stage can decide it, ending the mediation as `Denied`. See [Decisions and Refusals](../mediation/decisions-and-refusals.md). |
| Domain event staging | Draining a scoped `IDomainEventCollector` into `ITransactionalOutbox` at `HandlerPriorities.Persistence`, before the unit-of-work commit. See [Transactional Outbox](../durable-messaging/outbox.md). |
| Single-flight lease | A named renewable lease (`IRecurringCommandLease`) that runs a recurring pass on at most one replica. See [Recurring Commands](../policies/recurring-commands.md). |
| Command batch | Several commands sent as one atomic unit through `ICommandBatchMediator.SendManyAsync` or `TrySendManyAsync`. They run one at a time in list order through one dispatch scope, and the unit of work commits once after all of them, or rolls back on the first denial, validation failure, fault, or cancellation. See [Commands](../mediation/commands.md). |
| Subscriber name | The stable name per-handler outbox delivery records for an event handler: the `[SubscriberName]` value when the handler carries one, the explicit name when the handler type was registered with one, otherwise the handler's full type name. Dispatch matches a recorded value against both spellings. See [Transactional Outbox](../durable-messaging/outbox.md). |
| Immediate dispatch | Dispatch of the outbox envelopes a mediation staged, right after its unit of work commits, for handlers or events marked `[DispatchImmediately]`, enabled with `OutboxModuleBuilder.EnableImmediateDispatch`. A successful dispatch marks the envelope published; a failed one is left to the outbox processor. See [Transactional Outbox](../durable-messaging/outbox.md). |
| Fallback delay | `OutboxImmediateDispatchOptions.FallbackDelay` (30 seconds by default): how long an immediate envelope stays invisible to the outbox processor after staging, so the processor delivers it when the process stops before dispatching. It must be greater than `Timeout`. See [Transactional Outbox](../durable-messaging/outbox.md). |

## Durable Messaging Entry Points

LiteBus keeps domain-specific names instead of one generic store verb:

| Term | API | Meaning |
| --- | --- | --- |
| Accept | `IInbox.AcceptAsync` | Store a command-shaped message for later **execution** by the inbox processor. |
| Enqueue | `IOutbox.EnqueueAsync` | Store an event-shaped message for later **publication** by the outbox processor. |
| Schedule | `MessageVisibility` on `InboxAcceptMetadata` / `OutboxEnqueueMetadata` | Accept or enqueue with a future `VisibleAfter` timestamp. |

| Term | Definition |
| --- | --- |
| Inbox | Storage that accepts messages through `IInbox.AcceptAsync` for later execution. See [Durable Inbox](../durable-messaging/inbox.md). |
| Outbox | Storage that records messages through `IOutbox.EnqueueAsync` for later publication. See [Transactional Outbox](../durable-messaging/outbox.md). |
| Envelope | The stored form of an accepted or enqueued message (`InboxEnvelope` or `OutboxEnvelope`), carrying the contract name and version, payload, lease, and delivery status. See [Durable Messaging](../durable-messaging/README.md). |
| Stable contract | Persisted message identity, made of a name plus an integer version. |
| Lease | Temporary row ownership so concurrent workers do not process the same envelope twice. |
| Dispatcher | `IInboxDispatcher` or `IOutboxDispatcher`, which executes or publishes a leased envelope. |
| Processor | `PipelinedInboxProcessor` or `PipelinedOutboxProcessor`, which leases rows and invokes dispatchers. |
| Dead-letter | Terminal state after retry exhaustion. |
| Store | A persistence adapter that implements the inbox, outbox, or saga roles. See [Storage Adapters](../integrations/storage/README.md). |
| Ingress | A broker consumer that accepts deliveries into the inbox. See [Durable Inbox](../durable-messaging/inbox.md). |
| Transactional write | A durable accept or enqueue that joins the caller's transaction through `ITransactionalInbox` or `ITransactionalOutbox`, so the domain change and the envelope commit together. See [Transactional Writes](../durable-messaging/transactional-writes.md). |

## Sagas and Projections

| Term | Definition |
| --- | --- |
| Saga | A correlated long-running state machine that reacts to several messages over time, such as order fulfillment from payment and shipment events. See [Sagas](../durable-messaging/sagas.md). |
| Saga Orchestrator | The checkpointed step runner behind `ISagaOrchestrator<TState, TTrigger>`, configured with `SagaStep<TState>` values and reporting `StepOutcome` (`Completed`, `Held`, `Failed`, `Faulted`). A held step schedules a later wakeup through the outbox. See [Sagas](../durable-messaging/sagas.md). |
| Correlation | The business key that groups messages for one saga instance. |
| Projection | A read model built by applying events through a projection handler, one write at a time through `ProjectionWrite<TReadModel, TKey>`. An enriched projection reads `IMessageContext<TContext>` data supplied by a context loader. See [Projections](../policies/projections.md). |
| Ordering key | The per-event ordering position a projection or fan-out uses to apply messages in sequence. See [Ordering and Paged Fan-Out](../durable-messaging/ordering-and-fan-out.md). |

## Registration Vocabulary

| Term | Definition |
| --- | --- |
| `ILiteBusBuilder` | Package-neutral `Modules` entry during `AddLiteBus`. Installed packages add their own `Add*` feature extensions. See [Hosting, Dependency Injection, and OpenTelemetry](../integrations/hosting-and-di.md). |
| `Use*` extension | Nested registration on `InboxModuleBuilder` or `OutboxModuleBuilder` (storage, dispatch, ingress). Each maps to one NuGet package. See [Package and Feature Index](packages.md). |
| Manifest | `LiteBusHostManifest` listing `IStartupTask`, `IBackgroundService`, and `IDiagnosticCheck` types. See [Architecture Overview](architecture.md). |
| `UseInProcessDispatch` | Nested inbox builder extension registering `LiteBus.Inbox.Dispatch.InProcess`, which replays leased envelopes through `ICommandMediator`. See [Durable Inbox](../durable-messaging/inbox.md). |
| `UseInProcessDispatch` | Nested outbox builder extension registering `LiteBus.Outbox.Dispatch.InProcess`, which publishes leased envelopes through `IEventMediator`. See [Transactional Outbox](../durable-messaging/outbox.md). |

## PostgreSQL Schema Versions by Component

| Term | Definition |
| --- | --- |
| Schema version | Physical table contract recorded per component. PostgreSQL inbox uses version **1**. PostgreSQL outbox and saga use version **2**. See [PostgreSQL Storage](../integrations/storage/postgresql.md) and [Migrating to v8](../migration/v8.md). |
| Create script | `GetCreateScript()` renders current-version DDL for a new table. See [PostgreSQL Storage](../integrations/storage/postgresql.md). |
| `EnsureAsync` / `ValidateAsync` | These methods run opt-in host bootstrap or validate-only startup checks for PostgreSQL stores. |

## Delivery Semantics

| Term | Definition |
| --- | --- |
| At-least-once | Processors and brokers may deliver the same message more than once. Handlers must be idempotent. See [Durable Messaging](../durable-messaging/README.md). |
| Exactly-once effect | Exactly-once effect is your responsibility: idempotency keys, deduplication, and handler design. It is not a broker guarantee. |
| Idempotency key | `InboxAcceptMetadata.Idempotency` or `OutboxEnqueueMetadata.Idempotency` for store-level deduplication on accept or enqueue. |

## Next

- [The Handler Pipeline](../mediation/pipeline.md): the stages behind the pipeline words.
- [Decisions and Refusals](../mediation/decisions-and-refusals.md): denied, invalid, answered, failed, and canceled in depth.
- [Architecture Overview](architecture.md): roles, composition, and the host manifest behind the registration terms.
- [Package and Feature Index](packages.md): the package behind each capability named here.
