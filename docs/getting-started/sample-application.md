# Sample Application

The LiteBus.Sample application composes mediation and durable messaging in one runnable program. You run it with no database and no broker, then trace each endpoint to the handler and pipeline stages behind it.

Prerequisites: a clone of the repository and the .NET 10 or .NET 11 SDK. Start from [Getting Started](README.md) if you have not registered the modules yet.

## Why and When to Use

Use the sample when you want a complete composition to run and inspect before you wire the same modules into your own service. Each folder pairs one LiteBus concept with the smallest handler that demonstrates it.

Do not copy the sample storage into production. Ledgers and message stores live in process memory, so a restart loses sample state and no atomic database transaction spans a domain write and a message row.

## How to Run

Run the application from the repository root:

```bash
dotnet run --project samples/LiteBus.Sample
```

`Program.cs` scans the application assembly for command, query, and event handlers, enables auditing for commands and queries with a console trail, and registers an inbox and an outbox with in-memory storage, in-process dispatch, immediate outbox dispatch, and processors that poll every 100 milliseconds. Six endpoints drive the composition:

| Route | Mediator call | Result |
| --- | --- | --- |
| `POST /payments` | `IInbox.AcceptAsync` | 202 Accepted with a receipt |
| `GET /payments/{paymentId}` | `IQueryMediator.QueryAsync` | Payment status or 404 |
| `POST /batches/payments` | `ICommandBatchMediator.TrySendManyAsync` | 200 committed or 422 rolled back |
| `GET /batches/payments/{paymentId}` | Batch ledger read | Batch payment status or 404 |
| `POST /immediate-orders` | `ICommandMediator.TrySendAsync` | 201 Created or 422 invalid |
| `GET /immediate-orders/{orderId}` | Immediate order ledger read | Order status or 404 |

A payment amount above 10000 is denied by `RequireSecondApproverGuard`. A payment identifier the ledger already holds is answered by `SkipAppliedPaymentShortcut` without running the handler again. A non-positive amount fails validation and collects every validator failure in one result. When one batch entry is refused, the batch unit of work rolls back every entry and the endpoint returns 422 with nothing applied. An immediate order commits and dispatches `OrderPlacedImmediately` before the endpoint responds, so a successful call returns 201 Created.

## File Map

Each row names the sample files and the documentation page that explains the concept.

| File | LiteBus concept |
| --- | --- |
| `Program.cs` | Module registration, endpoints, inbox and outbox composition. See [Getting Started](README.md). |
| `Commands/ProcessPaymentCommand.cs` and handler | Result-less command that stages the ledger write and `PaymentProcessed` in one unit of work. See [Commands](../mediation/commands.md) and [Transactional Outbox](../durable-messaging/outbox.md). |
| `Commands/ProcessPaymentCommandValidator.cs` | Validator failures collected as `Validity` before the handler runs. See [Validation and Inbound Parsing](../mediation/validation.md). |
| `Commands/RequireSecondApproverGuard.cs` | Guard denial for payments above the approval threshold. See [The Handler Pipeline](../mediation/pipeline.md). |
| `Commands/SkipAppliedPaymentShortcut.cs` | Shortcut answer for a payment the ledger already applied. See [The Handler Pipeline](../mediation/pipeline.md). |
| `Queries/GetPaymentStatusQuery.cs`, handler, and `PaymentStatus.cs` | Single-result query that returns a status DTO. See [Queries and Streaming](../mediation/queries.md). |
| `Events/PaymentProcessed.cs` and handler | Event recorded in the outbox and published to its handler. See [Events](../mediation/events.md). |
| `Auditing/ConsoleAuditTrail.cs` | `IAuditTrail` sink that writes audit records to the log. See [Auditing](../policies/auditing.md). |
| `CommandBatches/ApplyBatchPaymentCommand.cs`, handler, validator, ledger, and `SampleUnitOfWork.cs` | Batch mediation with one staged commit and full rollback on refusal. See [Unit of Work and Domain Events](../mediation/unit-of-work-and-domain-events.md). |
| `ImmediateDispatch/PlaceImmediateOrderCommand.cs`, handler, `OrderPlacedImmediately`, and ledger | Transactional outbox write dispatched immediately after commit. See [Transactional Outbox](../durable-messaging/outbox.md). |
| `PaymentLedger.cs` | In-memory payment state read by the handler, shortcut, and query. |
| `Documentation/ModuleRegistrationSnippet.cs` | Compiled registration snippet quoted in [Getting Started](README.md). |

For application state that must commit together with an inbox or outbox row, replace the in-memory stores with a PostgreSQL, Entity Framework Core, SQLite, Marten, or In-Memory store adapter and use the matching transactional writer. SQLite stores need `EnableAmbientTransactionProvider()` for the ambient transaction pattern. See [Transactional Writes](../durable-messaging/transactional-writes.md) and [Storage Adapters](../integrations/storage/README.md). The [Durable Messaging Walkthrough](../durable-messaging/walkthrough.md) builds the persistent version step by step.

## Next

- [Getting Started](README.md) to register the same modules in your own project
- [LiteBus Cheat Sheet](cheat-sheet.md) to keep the mediator calls on one page
- [Unit of Work and Domain Events](../mediation/unit-of-work-and-domain-events.md) to learn staged commits and rollback
- [Durable Messaging Walkthrough](../durable-messaging/walkthrough.md) to replace in-memory stores with persistent ones
