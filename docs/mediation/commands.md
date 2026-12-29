# Commands

A command asks LiteBus to change state through exactly one handler. Use it for a write the caller starts now and expects to succeed, be refused, or return a small value such as a new id.

Prerequisites: [Core Mediation](README.md), and [The Handler Pipeline](pipeline.md) if the stage order around a handler is new to you.

## Why and When to Use

A state change needs one owner, validation before any state moves, and a commit boundary tied to the outcome of the call. A command gives you all three: exactly one handler runs the business logic, validators and guards stop bad input first, and the unit of work completes when the pipeline finishes. Choose a command when the caller starts the change now and the outcome belongs to that caller.

Do not use a command when:

- The work only reads state. Use a [Query](queries.md) instead.
- The action announces a fact that already happened. Use an [Event](events.md) instead.
- The work must run later, survive a process stop, or arrive at least once. Store it through the [Durable Inbox](../durable-messaging/inbox.md) instead.
- Several steps must run across messages, time, or processes in a defined sequence. Use a [Saga](../durable-messaging/sagas.md) instead.

## Define and Handle a Command

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Mediation/OrderMediationSnippets.cs#order-command-and-handler -->
```csharp
public sealed record PlaceOrder(Guid CustomerId, decimal TotalAmount) : ICommand<Guid>;

public sealed class PlaceOrderValidator : ICommandValidator<PlaceOrder>
{
    public Task<Validity> ValidateAsync(PlaceOrder command, CancellationToken cancellationToken = default)
    {
        if (command.CustomerId == Guid.Empty)
            return Task.FromResult(Validity.Invalid("CustomerId is required.", nameof(command.CustomerId)));

        if (command.TotalAmount <= 0m)
            return Task.FromResult(Validity.Invalid("TotalAmount must be positive.", nameof(command.TotalAmount)));

        return Task.FromResult(Validity.Valid);
    }
}

public sealed class PlaceOrderHandler : ICommandHandler<PlaceOrder, Guid>
{
    private readonly IOrderGateway _orders;

    public PlaceOrderHandler(IOrderGateway orders) => _orders = orders;

    public async Task<Guid> HandleAsync(PlaceOrder command, CancellationToken cancellationToken = default)
    {
        var orderId = Guid.NewGuid();
        await _orders.CreateAsync(orderId, command.CustomerId, command.TotalAmount, cancellationToken).ConfigureAwait(false);
        return orderId;
    }
}
```

You pick one of two contracts. Use `ICommand` when the caller needs only success or failure. Use `ICommand<TResult>` when the caller needs a value back, most often the identity of something the command created. Keep a returned value small; returning a generated id from the same call avoids a follow-up query, and a command is not a query.

| Command contract | Handler interface | Handler method |
| --- | --- | --- |
| `ICommand` | `ICommandHandler<TCommand>` | `Task HandleAsync(TCommand, CancellationToken)` |
| `ICommand<TResult>` | `ICommandHandler<TCommand, TResult>` | `Task<TResult> HandleAsync(TCommand, CancellationToken)` |

Two rules define a command: it is handled by exactly one handler, and it expresses an intent to change something. When no handler survives filtering, mediation throws `NoHandlerFoundException`. When more than one handler at the winning level survives, mediation throws `MultipleHandlerFoundException`. Whenever any direct handler survives, direct handlers win, and handlers registered for a base type apply only when no direct handler does. Both exceptions name the runtime type of the message, even when a non-generic send erased it to `ICommand`.

Model commands as immutable records or as classes with `init`-only properties, and name them for the action, such as `PlaceOrder`. Inject handler dependencies through the constructor. Handlers resolve from the container per mediation, so a scoped dependency such as a database context resolves once for each mediation.

## Validate Before the Handler Runs

A validator answers whether a command is well formed and nothing else. Return `Validity.Valid` when nothing is wrong, and return `Validity.Invalid` with each failure you found, as `PlaceOrderValidator` does in the snippet above. Every validator runs, LiteBus collects the failures so the caller sees all of them at once, and a failed validation reports `MediationOutcome.Invalid` without reaching the main handler.

Use `ICommandPreHandler<TCommand>` with `PreHandleAsync` for checks that need current state rather than the shape of the command, such as confirming a name is still unique. Throwing in a pre-handler stops the pipeline before any state changes. See [Validation and Inbound Parsing](validation.md) for validator and parser roles.

A post-handler runs after the main handler returns successfully and receives the command plus its result; use it to publish a follow-up event or refresh a cache. `ICommandPostHandler<TCommand, TResult>` receives the typed result, and `ICommandPostHandler<TCommand>` receives it as `object?`. An error handler runs when any stage throws: by default the outcome stays `MessageErrorOutcome.Unhandled` and LiteBus rethrows the original exception with its stack trace intact, while `context.Outcome = MessageErrorOutcome.Handled` recovers the mediation, with `context.HandledResult` supplying the fallback value for a result-bearing command. See [The Handler Pipeline](pipeline.md) for the full stage order.

## Register and Send a Command

Register handlers with the command module through `AddCommands`, then `Register` or `RegisterFromAssembly` on the command module builder. Inject `ICommandMediator` in the caller and call `SendAsync` with the command, optional `CommandMediationSettings`, and the cancellation token last.

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| Register each handler with the command module | Required | Send throws `NoHandlerFoundException` |
| Key retryable sends with command idempotency | Optional | A retry runs the handler again; see [Command Idempotency](../policies/idempotency.md) |
| Turn on `ForbidNestedCommands()` | Optional | A nested send commits before the outer command fails |
| Turn on `ForbidMultipleCommandsPerScope()` | Optional | A second standalone send in one scope commits twice |

```csharp
public sealed class OrderCheckout
{
    private readonly ICommandMediator _commands;

    public OrderCheckout(ICommandMediator commands) => _commands = commands;

    public Task<Guid> PlaceAsync(Guid customerId, decimal totalAmount, CancellationToken cancellationToken)
        => _commands.SendAsync(new PlaceOrder(customerId, totalAmount), cancellationToken: cancellationToken);
}
```

`SendAsync` throws on denial and validation failure. When a refusal is a routine branch rather than a fault, call `TrySendAsync` and read the outcome value instead of catching an exception; a fault still throws from `TrySendAsync`. To check whether a command would be permitted without running it, call `EvaluateAsync`, which runs only the guard and validator stages and claims nothing. See [Decisions and Refusals](decisions-and-refusals.md). Pass `CommandMediationSettings` to filter handlers per call with tags or a predicate, or to carry context items through the pipeline; see [Routing, Filtering, and Generic Handlers](routing-and-dispatch.md).

## Command Batches

`ICommandBatchMediator` sends several commands as one atomic batch: one dispatch scope, list order, and a single unit-of-work commit after every command passes, or a rollback at the first failure. Inject `ICommandBatchMediator` and call `SendManyAsync` to throw on any non-committed ending, or `TrySendManyAsync` to receive refusals as a `CommandBatchResult`. No builder method enables batches: `CommandModule.Build()` registers `ICommandBatchMediator` with the same lifetime as `ICommandMediator`, in the `LiteBus.Commands` package, with the contracts in `LiteBus.Commands.Abstractions`.

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Mediation/OrderMediationSnippets.cs#command-batch-and-nesting -->
```csharp
public sealed record CloseBillingDay(DateOnly BusinessDay) : ICommand;
public sealed record AccruePlatformFees(DateOnly BusinessDay) : ICommand;

public static class BillingBatchUsage
{
    public static Task<CommandBatchResult> RunDailyCloseAsync(
        ICommandBatchMediator batches,
        DateOnly businessDay,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ICommand> commands =
        [
            new CloseBillingDay(businessDay),
            new AccruePlatformFees(businessDay),
        ];

        return batches.TrySendManyAsync(commands, cancellationToken: cancellationToken);
    }

    public static void ConfigureNestingGuards(CommandModuleBuilder commands)
    {
        commands
            .RegisterFromAssembly(typeof(PlaceOrder).Assembly)
            .ForbidNestedCommands()
            .ForbidMultipleCommandsPerScope();
    }
}
```

Execution order and the single commit follow one set of rules:

- One batch creates one `IMessageDispatchScope`. Every command resolves its handlers, unit of work, outbox, and domain event collector from that scope, so all commands share the scoped unit of work, the transactional outbox, and the collector.
- Commands run one at a time in list order, each through its full pipeline, and never in parallel, because a scoped `DbContext` is not thread-safe.
- The per-command unit-of-work completion handler neither commits nor rolls back inside a batch. The batch calls `IUnitOfWorkBoundary.BeginAsync` once before the first command when the registered unit of work implements that boundary, `IUnitOfWork.CommitAsync` once after every command passed, and `RollbackAsync` when the batch stops or the commit throws. The commit step uses `CancellationToken.None`, matching the single-command commit, and the caller token is checked before each command.
- A command counts as passed when its outcome is `Succeeded` or `Answered`; a shortcut answer, including an idempotent repeat, stops nothing. The first command whose outcome is `Denied`, `Invalid`, a fault, or a cancellation stops the batch, and no later command runs.
- Staged domain events from every command land in the shared outbox and commit or roll back with the batch.
- An empty list returns `Committed` with no entries, opens no scope, and calls no unit-of-work method. A null list throws `ArgumentNullException`; a null element throws `ArgumentException` naming the index.
- Commands that implement `ICommand<TResult>` are accepted and run, but their values are not returned.

When no unit of work is registered, a batch still runs in one scope and stops at the first failure, but it has nothing to commit and atomicity depends entirely on your application. A large batch holds its locks for its whole run, so split work into smaller batches in the calling code; LiteBus never splits a batch, because splitting would break atomicity. For a source that produces one command per item on an interval, use [Recurring Commands](../policies/recurring-commands.md) instead of one growing batch.

`SendManyAsync` rethrows the exception the failing command raised, the same exception `SendAsync` would raise for that command, plus any fault or commit exception, after the rollback steps have run. `TrySendManyAsync` returns `RolledBack` with `FailedIndex` set for a refusal stop, while a fault, a cancellation, or a failed commit propagates as an exception. Pass `CommandBatchSettings` to apply one `CommandMediationSettings` to every command; each command receives its own copy of `Items`, so one command cannot see items another command wrote.

| API | Role |
| --- | --- |
| `ICommandBatchMediator.SendManyAsync` | Throws unless the batch committed |
| `ICommandBatchMediator.TrySendManyAsync` | Returns refusals as a `CommandBatchResult` |
| `CommandBatchResult` | `Outcome`, `Entries` in input order, and `FailedIndex` |
| `CommandBatchOutcome` | `Committed` or `RolledBack` |
| `CommandBatchEntryResult` | `Index`, `CommandType`, `Executed`, and `Result` |
| `IdempotencyRefusalCodes.DuplicateKeyInBatch` | `litebus.batch.duplicate_idempotency_key` |

A batch cannot start inside another batch: `SendManyAsync` or `TrySendManyAsync` called from a handler running inside a batch throws `InvalidOperationException`, because a nested batch would commit independently of the batch that contains it. A plain `SendAsync` from such a handler is not refused at runtime; it opens its own scope and commits on its own. Analyzer LB1023 reports that nested send at build time when its option is on; see the nesting guards below.

Idempotency settles once for the whole batch, never per command and regardless of store type. On commit, `CompleteAsync` for every pending claim runs before `CommitAsync` for an unmarked store and after it for a marked store, with the same retry and logging rule as single commands. On rollback, `ReleaseAsync` runs for every pending claim. Two commands in one batch that resolve to the same scoped idempotency key stop the batch: the second is refused with `litebus.batch.duplicate_idempotency_key`, detected from the pending claims before the store is asked. See [Command Idempotency](../policies/idempotency.md).

Auditing follows the same settle-once shape. The audit writer builds each command record as usual but buffers it with the `litebus.batch.id` property instead of calling `IAuditTrail`. On commit, the buffer is written in order before `CommitAsync`. On rollback, each buffered record that reported success is rewritten to `Failed` with `litebus.batch.rolled_back`, the stopping command keeps its own outcome, commands that never ran get no record, and the buffer is written after `RollbackAsync`. A trail that writes into the rolled-back transaction loses these records, which matches a failed single command. See [Auditing](../policies/auditing.md).

Batch telemetry runs on the existing `LiteBus.Mediation` meter and activity source, with one activity per batch and each command mediation activity as its child. These names are public contract, so a rename or removal is a breaking change, and they record only when telemetry is enabled:

| Instrument | Constant | Meaning |
| --- | --- | --- |
| `litebus.mediation.batch` | `LiteBusMediationTelemetry.BatchActivityName` | Activity per batch |
| `litebus.mediation.batch.duration` | `LiteBusMediationTelemetry.BatchDurationInstrumentName` | Histogram in seconds, tagged `litebus.batch.outcome` |
| `litebus.mediation.batch.size` | `LiteBusMediationTelemetry.BatchSizeInstrumentName` | Histogram of the command count |
| `litebus.batch.outcome` | `LiteBusMediationTelemetry.BatchOutcomeAttributeName` | `committed` or `rolled_back` |

For tests, `TestCommandBatchMediator` in the `LiteBus.Testing.Mediation` package records every batch and returns a configurable result. `Batches` and `BatchSettings` return snapshots aligned by call index, `NextResult` stubs one result and resets after one call, and `RefuseAt(index, refusal)` stops every batch at one index until `Clear()` runs:

```csharp
public static async Task<CommandBatchResult> ProbeBatchDoubleAsync()
{
    var batches = new TestCommandBatchMediator();
    batches.RefuseAt(1, MediationResult.Denied("Billing day already closed."));

    return await batches.TrySendManyAsync(
        [
            new CloseBillingDay(new DateOnly(2026, 1, 31)),
            new AccruePlatformFees(new DateOnly(2026, 1, 31)),
        ]);
}
```

A batch does not cover dependent sequences that pass one command result into the next command; generate identifiers in the caller or react to events. Batching events or queries, committing several inbox messages in one transaction, and distributed transactions are also out of scope.

## Nesting Guards

Each command commits in its own pipeline, so a nested send commits before the outer command finishes: when the outer command then fails, the inner change is already stored with nothing to undo it. `ConfigureNestingGuards` in the batch snippet above registers both guards. Call `ForbidNestedCommands()` on the command module builder to forbid a command sent while the enclosing mediation already handles a command. The nested send throws `NestedMediationException` before the inner pipeline starts, naming both message types through `OuterMessageType` and `InnerMessageType`, with a human-readable `Reason` and the code `commands.nested-command` for a boundary to switch on. Calling `ForbidNestedCommands()` twice on one composition fails with the registry duplicate-module error. The check runs as an `IMediationNestingRule` evaluated before the inner pipeline starts, so an application can add its own rules; see [Execution Context and Identity](execution-context.md) for the `Parent` chain the rule reads.

Only a command under a command is denied by `ForbidNestedCommands()`. A query nested in a command stays allowed, an event published through the outbox is not nesting, and an event published in process from a command is allowed; a command sent from that event handler is denied, because the command ancestor is found through the chain. A reaction to a stored envelope runs as a root mediation with a cause and no parent, so a command sent from an outbox or inbox reaction is not nested and stays allowed. Put follow-up work in the reaction to the outer command outcome instead of sending inline.

Call `ForbidMultipleCommandsPerScope()` when a handler outside the command axis, such as a boundary or adapter handler, delegates to an internal command. One standalone command, or one batch, keeps one atomic commit boundary in the enclosing scope. A second standalone command in the same enclosing non-command mediation scope would commit twice and leave partial writes if the second command fails, so this guard denies the second send with `NestedMediationException` before its pipeline starts. Pair the two guards for complete write-boundary enforcement.

Analyzer LB1023 is the build-time counterpart for `ForbidNestedCommands()`. It reports a command handler, pre-handler, or post-handler that sends a command, sends a batch, publishes an event, or mediates another message through `ICommandMediator`, `ICommandBatchMediator`, `IEventMediator`, or `IMessageMediator` inside its handle method. Reads through `IQueryMediator`, custom `IReadOnlyMessage` messages, and `EvaluateAsync` guard checks are not reported, because they nest no unit of work. The rule reports only when `litebus_forbid_nested_commands` is `true`, because an analyzer cannot see a `ForbidNestedCommands()` call made in another compilation:

```ini
# .editorconfig
[*.cs]
litebus_forbid_nested_commands = true
```

Without the option the rule reports nothing. The analyzer reads both `.editorconfig` and `.globalconfig` entries, and a per-file section overrides the project-wide value. The runtime setting stays the guarantee.

Analyzer LB1036 is the build-time counterpart for `ForbidMultipleCommandsPerScope()`. It reports a non-command message handler that dispatches more than one independent command commit boundary along one execution path, sequentially or inside a loop, through `ICommandMediator` or `ICommandBatchMediator`. Mutually exclusive `if` and `else` branches, guard-clause early returns, and `switch` cases are not reported. The rule reports only when its option is `true`. Use `ICommandBatchMediator` when several commands must commit atomically, or coordinate separate commits asynchronously through the outbox or a saga:

```ini
# .editorconfig
[*.cs]
litebus_forbid_multiple_commands_per_scope = true
```

## Defer a Command to the Inbox

`SendAsync` runs the command now in the current process. `IInbox.AcceptAsync` stores the command instead and returns a receipt; a processor runs it later with at-least-once delivery. Defer only commands without a result, because a stored command runs with no caller waiting for a value. Make deferred handlers safe to run twice by keying them on an idempotency value:

```csharp
public sealed record CapturePayment(Guid PaymentId, decimal Amount) : ICommand;

public sealed class PaymentCaptureIntake
{
    private readonly IInbox _inbox;

    public PaymentCaptureIntake(IInbox inbox) => _inbox = inbox;

    public Task<InboxReceipt<CapturePayment>> AcceptAsync(Guid paymentId, decimal amount, CancellationToken cancellationToken)
        => _inbox.AcceptAsync(
            InboxAcceptItem<CapturePayment>.From(
                new CapturePayment(paymentId, amount),
                InboxAcceptMetadata.Immediate with
                {
                    Idempotency = new Idempotency.Keyed($"payment:{paymentId}"),
                }),
            cancellationToken);
}
```

See the [Durable Inbox](../durable-messaging/inbox.md) for stores, dispatch adapters, and the processor, and [Command Idempotency](../policies/idempotency.md) for keyed declarations on the command itself.

## Next

- [Queries and Streaming](queries.md): reads with a single result or a stream.
- [The Handler Pipeline](pipeline.md): the full stage order around a command handler.
- [Durable Inbox](../durable-messaging/inbox.md): store commands for later execution.
