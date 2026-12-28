# Core Mediation

Core mediation routes each message to a handler and runs the shared pipeline around it. You pick the axis that matches the intent, register handlers with the module builder, and send through the typed mediator for that axis.

Prerequisites: [Getting Started](../getting-started/README.md) and [LiteBus Cheat Sheet](../getting-started/cheat-sheet.md) if you have not composed a LiteBus module yet.

## Why and When to Use

You use core mediation when application code must execute a handler with guards, validation, unit-of-work completion, telemetry, and audit capture applied around it in one consistent order. Pick the axis by the intent of the message, not by the shape of the handler: a write the caller starts now is a command, a read is a query, and a fact that already happened is an event. You do not use core mediation for delivery guarantees across a process or broker boundary; durable acceptance and dispatch live in [Durable Messaging](../durable-messaging/README.md).

## Choose the Axis

| Axis | You send through | Handler count | Result |
| --- | --- | --- | --- |
| Commands | `ICommandMediator.SendAsync` | Exactly one | Optional value |
| Command Batches | `ICommandBatchMediator.SendManyAsync` | One per command, in list order | Commit, or the failing exception |
| Queries | `IQueryMediator.QueryAsync` | Exactly one | One value |
| Streaming Queries | `IQueryMediator.StreamAsync` | Exactly one stream handler | Async stream of values |
| Events | `IEventMediator.PublishAsync` | Zero or more | Nothing |
| Direct Message Mediation | `IMessageMediator` | One, or one stream handler | Value, outcome, or stream |

Send a [Command](commands.md) when the caller starts a state change now and needs success, a refusal, or a small result such as a new order id. Send several commands through a [Command Batch](commands.md#command-batches) when they must commit together or not at all. Send a [Query](queries.md) for one read value and a streaming query when the caller consumes a large result set item by item. Publish an [Event](events.md) after a fact is committed and let subscribers react. Use [Direct Message Mediation](direct-mediation.md) through `IMessageMediator` when a custom message fits no axis marker and you still need the pipeline.

## How Every Axis Resolves Handlers

You register handlers through the owning module builder with `Register` or `RegisterFromAssembly`, and the mediator resolves them per call. A direct handler wins whenever one survives filtering; a handler registered for a base type applies only when no direct handler does. The single-handler axes throw `NoHandlerFoundException` when no handler survives and `MultipleHandlerFoundException` when more than one handler at the winning level survives, and both exceptions name the runtime type of the message. Events differ by design: publishing with zero handlers succeeds unless the publish settings require a handler.

Every axis runs the same pipeline stages around the main handler: guards, validators, shortcuts, pre-handlers, context loaders, the handler, post-handlers, error handlers on faults, and completion handlers. Per-call settings carry routing filters, context items, identity, and cause. See [The Handler Pipeline](pipeline.md) for the full stage order and [Routing, Filtering, and Generic Handlers](routing-and-dispatch.md) for selecting handlers per call.

## Pages in This Section

- [Commands](commands.md): state-changing requests with exactly one handler, atomic command batches, and the nesting guards.
- [Queries and Streaming](queries.md): single-result reads and streamed reads under a read-only handler contract.
- [Events](events.md): broadcast committed facts to zero or more in-process handlers.
- [Direct Message Mediation](direct-mediation.md): mediate custom messages through `IMessageMediator` without an axis marker.
- [The Handler Pipeline](pipeline.md): the stage order every axis shares around its handlers.
- [Decisions and Refusals](decisions-and-refusals.md): read denials and validation failures as values instead of catching exceptions.
- [Validation and Inbound Parsing](validation.md): reject malformed messages before the main handler runs.
- [Routing, Filtering, and Generic Handlers](routing-and-dispatch.md): select handlers per call with tags, predicates, and generic registrations.
- [Execution Context and Identity](execution-context.md): identity, cause, and shared items for one mediation, including the parent chain the nesting guards read.
- [Unit of Work and Domain Events](unit-of-work-and-domain-events.md): commit boundaries and domain event collection inside command mediation.

## Next

- [Commands](commands.md): start here when your caller changes state.
- [Queries and Streaming](queries.md): add reads once commands own the writes.
- [Events](events.md): announce committed facts to in-process subscribers.
- [The Handler Pipeline](pipeline.md): learn the stages that run around every handler.
