# The Handler Pipeline

Every message you send through LiteBus passes through the same pipeline: guards, validators, shortcuts, pre-handlers, context loaders, main handlers, post-handlers, error handlers, and completion handlers. This page shows the stage order, how global and specific handlers interleave, and how a pre-stage decision stops the mediation before the main handler runs.

> **This page is for** a developer who registers a pipeline handler and wants to know where it runs.
>
> **After reading it** you can place each handler in the right stage and interpret the outcome each stage reports. For the validator stage in full, see [Validation](validation.md).

## The Stages

For one message, mediation runs these stages in this order:

1. **Guards** decide whether the message may proceed. A guard refuses by returning a verdict.
2. **Validators** decide whether the message is well-formed. A validator reports failures by returning a validity.
3. **Shortcuts** decide whether the answer is already known. A shortcut answers by returning a result, or denies when the refusal can only be decided at the shortcut stage. Either way the main handler never runs.
4. **Pre-handlers** prepare a message that is going to be handled. Throwing here stops the pipeline. Returning cannot stop it.
5. **Context loaders** (`PreStage.ContextLoad`) load shared state once per mediation after pre-handlers (including unit-of-work start and hold acquisition) and publish it through `IMessageContext<TContext>` for downstream handlers. Throwing stops the pipeline and routes through error handlers and fault refusal classification; returning cannot stop it.
6. **Main handler** does the work. It runs one handler for commands and queries, and all matching handlers for events.
7. **Post-handlers** react to success. They receive the message and the result.
8. **Error handlers** run only if an earlier stage threw. They receive the message, any partial result, and the exception.
9. **Completion handlers** run on every path, exactly once, and observe how the mediation ended.

```mermaid
flowchart LR
    A[Message sent] --> G1[Guards]
    G1 --> V1[Validators]
    V1 --> S1[Shortcuts]
    S1 --> B[Pre-handlers]
    B --> CL[Context loaders]
    CL --> C[Main handler]
    C --> D[Post-handlers]
    D --> E[Result returned]
    G1 -. denies .-> I[Denied]
    V1 -. reports failures .-> L[Invalid]
    S1 -. answers .-> J[Answered]
    S1 -. denies .-> I
    B -. throws .-> F[Error-handlers]
    CL -. throws .-> F
    C -. throws .-> F
    D -. throws .-> F
    F -. no error-handler .-> K[Exception rethrown]
    E --> H[Completion handlers]
    I --> H
    J --> H
    L --> H
    F --> H
    K --> H
```

When any of the first three stages decides, mediation skips the main handler, the post-handlers, and the error handlers, and still runs the completion stage.

Only the completion stage observes every ending. A post-handler never runs when a handler throws, and an error handler never runs for a refusal or a cancellation. Put anything that must know how a message ended, such as an audit record, a metric, or the close of a unit of work, in the completion stage.

## Global, Specific, and the Execution Order

You can register a handler against the concrete message type or against a base type or interface the message implements. LiteBus calls the first kind **direct** (specific) and the second **indirect** (global or polymorphic). A handler for `IEvent` or a base command runs for every concrete message beneath it. See [Polymorphic Dispatch](polymorphic-dispatch.md).

The two kinds run in a fixed order around the main handler:

| Stage | Order |
| --- | --- |
| Guards | Global (indirect) first, then specific (direct) |
| Validators | Global (indirect) first, then specific (direct); every validator runs |
| Shortcuts | Global (indirect) first, then specific (direct) |
| Pre-handlers | Global (indirect) first, then specific (direct) |
| Context loaders | Global (indirect) first, then specific (direct); never run during `EvaluateAsync` |
| Main handler | The handler(s) for the message |
| Post-handlers | Specific (direct) first, then global (indirect) |
| Error-handlers | Global (indirect) first, then specific (direct) |
| Completion handlers | Priority order only; the direct and indirect sets are merged |

Within each group, handlers run in ascending `[HandlerPriority]` order (default priority is `0`). The asymmetry between pre-handlers and post-handlers is deliberate: a global pre-handler such as authentication runs before any message-specific check, and a global post-handler such as audit logging runs after the message-specific reactions. Cross-cutting concerns wrap message-specific ones on both sides.

Priority orders handlers inside a stage. It never reorders the stages. Every guard runs before every validator, every validator before every shortcut, and every shortcut before every pre-handler, whatever priority each carries. [Deciding Whether the Work Happens](#deciding-whether-the-work-happens) explains why that fixed order matters.

The completion stage is the exception. It merges both sets into one collection sorted by `[HandlerPriority]`, with registration order breaking ties. Completion handlers observe an ending rather than wrap the handler, so the stage has no inner and outer sides to order. That order decides whether your unit of work commits before or after the audit record is produced. See [Auditing](auditing.md#making-a-record-atomic-with-its-change).

A custom mediation strategy reuses the same stage order through `RunAsyncPreStages` in the `LiteBus.Messaging` assembly. It tracks the outcome, the failure, and the reason as it runs, and passes all three to `RunAsyncCompletionHandlers` in a `finally`.

Each pre-handler, post-handler, and completion handler runs through the closed contract recorded in its descriptor at registration. One class can therefore implement pipeline contracts for several message types, and each dispatch reaches the right contract.

LiteBus also ships pipeline handlers of its own, such as the audit record writer. They run in a reserved priority band at or above `HandlerPriorities.ReservedFloor`, so a handler with no explicit priority always runs first. See [Handler Priority](handler-priority.md).

## Guard Discovery and Ordering

`RegisterFromAssembly` on the command, query, and event module builders discovers guards alongside every other pipeline contract. A scan treats a type as belonging to an axis when the type implements the axis guard contract (`ICommandGuard<T>`, `IQueryGuard<T>`, `IEventGuard<T>`) or a messaging-level pipeline contract whose message type is the axis marker or is constrained to it. The scan finds a closed `ICommandGuard<TransferCommand>` because its message is a command. It finds an open generic `AuthorizationGuard<T> where T : ICommand` through its constraint and closes it once for each message that satisfies the constraint. A scan skips a messaging-level guard constrained to neither axis, because closing it silently over every message of whichever axis happened to register it would surprise its author. Main handler contracts never cross axes.

Discovery finds a guard regardless of which file declares it, so ordering never depends on scan order.

The guards for one message run in this order. Every guard runs before any validator, because the stage order is fixed. Inside the guard stage, indirect guards registered for a base type or interface run before direct guards registered for the message. Inside each group, `[HandlerPriority]` orders ascending with `0` the default, and ties resolve by registration sequence.

Explicit `Register` calls work alongside a scan. Register the guards other handlers depend on explicitly and let the scan find the rest. The registry processes each type once, so a type named directly and reached again by a scan registers once and runs once. On the command builder, explicit registrations apply before assembly scans however the calls are ordered, so an explicit guard wins a priority tie against a scanned one. On the query and event builders, registrations apply in call order.

Assert the order with `IMessageReader.Explain`, which lists every step in run order:

```csharp
var plan = provider.GetRequiredService<IMessageReader>().Explain(typeof(TransferCommand));

var guards = plan.Steps
    .Where(step => step.Stage == "guard")
    .Select(step => step.HandlerType)
    .ToList();

Assert.Equal(
    new[] { typeof(SupportSessionGuard), typeof(TransferPolicyGuard) },
    guards);
```

Each step also carries `IsIndirect` and `IsClosedOpenGeneric`, so when one open generic definition covers a message both directly and indirectly, the plan records that double coverage explicitly. See [Inspecting the Plan](#inspecting-the-plan).

## Command and Query Pipeline

A command or query must resolve to exactly one main handler. Mediation throws `NoHandlerFoundException` when no handler survives filtering and `MultipleHandlerFoundException` when more than one handler at the winning level survives. Direct handlers registered for the message win whenever any survive, and indirect handlers registered for a base type are considered only when no direct handler survives. One direct handler plus one indirect handler resolves without throwing. Among indirect handlers, one registered for the message's own generic definition wins, and otherwise the one registered for the most-derived base type or interface does, as [Polymorphic Dispatch](polymorphic-dispatch.md#message-descriptor-resolution-precedence) describes. Both exceptions name the runtime type of the message, even when the caller passed the message typed as `ICommand` or `IQuery`.

The flow for a result-returning message is:

```text
decision = RunAsyncPreStages(message) // guards, validators, shortcuts, pre-handlers, context loaders; stops on the first decision
result = handler.HandleAsync(...)   // the one main handler
RunAsyncPostHandlers(message, result) // direct post, then indirect post
RunAsyncCompletionHandlers(context)   // one priority-ordered pass, always, in a finally
return result
```

## Context Loading

Implement `IMessageContextLoader<TMessage, TContext>` (or the axis variants `ICommandContextLoader<TCommand, TContext>`, `IQueryContextLoader<TQuery, TContext>`, and `IEventContextLoader<TEvent, TContext>`) when several handlers or a pure handler need state loaded once per mediation after parsers, unit-of-work start, and hold acquisition. A handler takes the scoped `IMessageContext<TContext>` carrier through its constructor and reads `.Value` without changing its handler signature.

```csharp
public sealed class OrderContextLoader : ICommandContextLoader<ShipOrderCommand, OrderContext>
{
    private readonly IOrderRepository _orders;

    public OrderContextLoader(IOrderRepository orders) => _orders = orders;

    public Task<OrderContext> LoadAsync(ShipOrderCommand message, CancellationToken cancellationToken = default)
        => _orders.LoadContextAsync(message.OrderId, cancellationToken);
}

public sealed class ShipOrderCommandHandler : ICommandHandler<ShipOrderCommand>
{
    private readonly IMessageContext<OrderContext> _context;

    public ShipOrderCommandHandler(IMessageContext<OrderContext> context) => _context = context;

    public Task HandleAsync(ShipOrderCommand message, CancellationToken cancellationToken = default)
    {
        var order = _context.Value;
        // Work with the loaded context inside the active unit of work and holds.
        return Task.CompletedTask;
    }
}
```

Loaders run at `PreStage.ContextLoad` and do not run during `EvaluateAsync`. Composition fails with `PipelineContractException` when any registered handler injects `IMessageContext<TContext>` without exactly one matching loader (direct, base-type, or marker-interface) for its message type; `LB1033` and `LB1034` report the same wiring mistakes at compile time.

### Post Stage Purpose

The post stage gives you two facts. A post-handler runs only after the main handler returns, and it runs before the completion stage, hence before a commit at `HandlerPriorities.UnitOfWork`.

That position fits a reaction that belongs to the successful path and must run inside the transaction, such as publishing the domain events an aggregate raised, enqueueing an outbox message, or appending to a projection the same commit flushes.

The commit itself does not belong there. A post-handler never runs when the main handler throws, so a commit placed there cannot decide anything about a failure. Everything LiteBus writes afterwards, including the audit record at `HandlerPriorities.Observability`, falls outside the transaction by construction. Commit from a completion handler at `HandlerPriorities.UnitOfWork` and gate it on `MessageCompletionContext.Outcome`.

A post-handler can replace the value the caller receives by setting `MessageResult` on the execution context. When a post-handler writes a non-null `MessageResult`, the caller receives that value instead of the handler's own result:

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Pipeline/TrimProductNamePostHandler.cs#pipeline-query-post-handler -->
```csharp
namespace LiteBus.Samples.Documentation.Pipeline;

/// <summary>
///     Replaces the product query result with a copy whose name is trimmed, after the handler returns.
/// </summary>
/// <remarks>
///     A post-handler may replace the result only with a value of the declared result type. The mediation casts
///     the replacement to <see cref="ProductDto" /> before returning it to the caller, so storing any other type
///     throws when the caller receives the result.
/// </remarks>
public sealed class TrimProductNamePostHandler : IQueryPostHandler<GetProductByIdQuery, ProductDto>
{
    /// <summary>
    ///     The execution context whose result this post-handler replaces.
    /// </summary>
    private readonly IExecutionContext _executionContext;

    /// <summary>
    ///     Initializes a new instance of the <see cref="TrimProductNamePostHandler" /> class.
    /// </summary>
    /// <param name="executionContext">The execution context whose result this post-handler replaces.</param>
    public TrimProductNamePostHandler(IExecutionContext executionContext)
    {
        ArgumentNullException.ThrowIfNull(executionContext);

        _executionContext = executionContext;
    }

    /// <inheritdoc />
    public Task PostHandleAsync(GetProductByIdQuery message, ProductDto? messageResult, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (messageResult is not null)
        {
            _executionContext.MessageResult = messageResult with { Name = messageResult.Name.Trim() };
        }

        return Task.CompletedTask;
    }
}
```

Stream queries carry their own post-handler contract, `IStreamQueryPostHandler<TQuery, TQueryResult>`, typed over `IAsyncEnumerable<TQueryResult>`. It runs after the consumer has fully enumerated the stream, so the stream object it receives is already consumed. Do not re-enumerate it unless its implementation supports it. To pass data from the stream handler to the post-handler, write to `IExecutionContext.Items` instead.

## Event Broadcast Pipeline

An event runs the decision stages and pre-handlers, then all matching main handlers, then post-handlers, then error handlers on failure. Main handlers group by priority and run according to the two concurrency switches on `EventMediationSettings.Execution`, as described in [Handler Priority](handler-priority.md) and the [Event Module](events.md).

If no main handler matches, publishing still runs global and message-specific pre-handlers, then returns without running post-handlers. Set `EventMediationSettings.ThrowIfNoHandlerFound = true` to throw `NoHandlerFoundException` after pre-handlers complete, which helps in tests that assert a handler exists.

## Error Propagation

When any stage throws a recoverable exception, the main flow stops and error handlers run. Each handler receives a typed `MessageErrorContext<TMessage, TResult>` backed by the shared outcome state, along with the caller cancellation token.

- If no error handler is registered, LiteBus rethrows the original exception with its stack trace preserved through `ExceptionDispatchInfo`.
- If error handlers run but leave `context.Outcome` as `Unhandled`, LiteBus also rethrows the original exception.
- A handler recovers by setting `context.Outcome` to `Handled`. For commands and queries that produce a result, it sets `context.HandledResult` to the fallback value the caller receives.
- A handler that sets `context.Outcome` to `Handled` on a result-bearing message without a usable `context.HandledResult` recovers the message, and the caller receives the default value (`null` for a reference type). Set `HandledResult` to hand the caller a fallback value instead.

Some faults bypass the error stage: a missing or ambiguous handler, a refusal, a cancellation, and an idempotency misconfiguration. They still reach the completion stage, which observes `Failed` with the exception, or `Canceled` for a cancellation. A unit of work therefore never commits, and an audit trail never records success for work that threw.

When an error handler recovers, completion still observes `Failed`, because a fault occurred. `MessageCompletionContext.Exception` is still null, because nothing propagated to the caller. That is what distinguishes a recovered fault from one that escaped, and it is why a completion handler that throws on a recovered path propagates its fault instead of having it suppressed.

An observing handler records the failure and leaves the default outcome unchanged, so the original exception still propagates:

```csharp
public sealed class AuditFailure : ICommandErrorHandler<ProcessPaymentCommand>
{
    public Task HandleErrorAsync(
        MessageErrorContext<ProcessPaymentCommand, object> context,
        CancellationToken cancellationToken = default)
    {
        // record the failure...
        return Task.CompletedTask; // the original exception still propagates
    }
}
```

## Turning Faults Into Refusals

Faults that surface after the decision stages have no guard verdict behind them. A duplicate key reported when a unit of work commits, or a concurrency fault from the main handler, reaches the caller as an exception that every application maps manually at its boundary. A fault refusal classifier moves that mapping into the pipeline: it recognizes the fault and names the refusal that the mediation ends with instead.

```csharp
public sealed class DuplicateKeyClassifier : IFaultRefusalClassifier
{
    public bool TryClassify(Exception exception, out Refusal refusal)
    {
        if (exception is DuplicateKeyException duplicate)
        {
            refusal = Refusal.Denied($"'{duplicate.Reference}' is already taken", "REFERENCE_TAKEN");
            return true;
        }

        refusal = default;
        return false;
    }
}

registry.AddMessaging(messaging =>
{
    messaging.UseFaultRefusalClassifier<DuplicateKeyClassifier>();
});
```

A recognized fault ends the mediation as the classifier's refusal. `TrySendAsync` and `TryQueryAsync` report it as a value, while `SendAsync` raises `LiteBusMessageDeniedException` or `LiteBusMessageInvalidException` per the refusal's outcome. Refusal mappers see it like any other refusal, and the audit outcome records the refusal rather than a failure. The fault stays available as the inner exception of the refusal exception, so the cause is never lost to a caller that catches it.

For PostgreSQL, `PostgreSqlConstraintRefusalClassifier` in the `LiteBus.Storage.PostgreSql` package recognizes unique violations (`23505`) and exclusion violations (`23P01`) on a configured constraint map, found anywhere in the inner exception chain:

```csharp
registry.AddMessaging(messaging =>
{
    messaging.UseFaultRefusalClassifierInstance(new PostgreSqlConstraintRefusalClassifier(
        new Dictionary<string, string> { ["ux_orders_reference"] = "ORDER_REFERENCE_TAKEN" }));
});
```

LiteBus also ships `EfCoreConcurrencyRefusalClassifier` in `LiteBus.Storage.EntityFrameworkCore`, which recognizes `DbUpdateConcurrencyException` and database conflicts, `MartenConcurrencyRefusalClassifier` in `LiteBus.Commands.Storage.Marten`, which recognizes `ConcurrencyException` and `ConcurrentUpdateException`, and `SqliteConstraintRefusalClassifier` in `LiteBus.Storage.Sqlite`, which recognizes SQLite unique and primary-key violations (2067 and 1555). Each classifier registers through `UseFaultRefusalClassifier` or `UseFaultRefusalClassifierInstance` like the PostgreSQL classifier above.

The rules:

- Classifiers are consulted in registration order and the first match wins, so register the most specific classifier first.
- Classifiers are singletons and must be stateless: a pure predicate over the exception, with no I/O and no side effects.
- A fault from any stage is offered, including the completion stage, where a commit fault becomes a refusal the caller branches on.
- Cancellation is never classified, and an exception that already carries a refusal is never reclassified.
- A classified fault skips the error handlers: it is a refusal, not a fault. Completion handlers still run, observing the refusal outcome.
- A classified completion fault supersedes the ending the mediation had reached. Handlers that already ran keep the outcome they observed, the remaining handlers do not run, and the caller receives the refusal exception. Refusal mappers do not apply there, because the main handler already produced the caller's value. Mediation telemetry likewise records the outcome observed when the completion stage began.
- `EvaluateAsync` reports a classified decision-stage fault as the denial or invalid decision that sending the message would produce.
- With no classifier registered, every fault behaves exactly as before.

## Deciding Whether the Work Happens

Three kinds of pre-stage handler can end a mediation before the main handler runs, and each answers a different question:

- A **guard** answers "may this happen". It refuses, and the refusal is security-relevant.
- A **validator** answers "is this well-formed". It reports failures, and malformed input is not a refusal.
- A **shortcut** answers "is this already done". It supplies the answer, and nothing was refused. It may also deny when the refusal can only be decided at the shortcut stage, such as an idempotency claim, and that denial ends the mediation exactly as a guard denial does.

All three decide by returning a value rather than throwing, so the pipeline must handle the decision and later stages cannot run by accident.

| Decision | Returned by | Meaning | Reported outcome | Recorded by an audit trail as |
| --- | --- | --- | --- | --- |
| `Verdict.Allow` | a guard | The message may proceed | not applicable | not applicable |
| `Verdict.Deny(reason, code)` | a guard | The message is refused | `MediationOutcome.Denied` | a denial |
| `Validity.Valid` | a validator | Nothing is wrong | not applicable | not applicable |
| `Validity.Invalid(...)` | a validator | The message is malformed | `MediationOutcome.Invalid` | invalid |
| `Shortcut.None` | a shortcut | No answer; the mediation proceeds | not applicable | not applicable |
| `Shortcut.Answer(reason)` | a shortcut | The work was already applied | `MediationOutcome.Answered` | a success |
| `Shortcut<T>.Answer(result, reason)` | a shortcut | The result was already known | `MediationOutcome.Answered` | a success |
| `Shortcut.Deny(reason, code)` | a shortcut | The message is refused where only the shortcut stage can decide | `MediationOutcome.Denied` | a denial |
| `Shortcut<T>.Deny(reason, code)` | a shortcut | The message is refused where only the shortcut stage can decide | `MediationOutcome.Denied` | a denial |

Separate contracts stop false entries in the list a security review reads. A cache hit refused nobody, a replayed idempotent command took effect the first time, and a malformed field is not an access decision. Keeping the three questions in separate contracts also lets the framework fix the order.

### Fixed Stage Order

The stage order is guards, then validators, then shortcuts, then pre-handlers, and no priority can change it. Each stage only sees input the previous one certified:

| Stage | Sees |
| --- | --- |
| Guard | Every message |
| Validator | Only messages the caller is allowed to send |
| Shortcut | Only well-formed messages the caller is allowed to send |
| Pre-handler | Only messages that are going to be handled |

Consider a cache registered globally for every query and an authorization check registered for one query. In a single pre-handler stage the global handler runs first, because indirect handlers precede direct ones, so the cache would answer a caller the authorization check would have refused. Priorities cannot fix that. Every author would have to remember the order, and the indirect-before-direct rule would still apply. ASP.NET Core documents the same hazard for its own stack: `UseOutputCache` must come after `UseAuthorization`, or cached content reaches unauthorized users. Because LiteBus owns its stages, it makes that mistake unrepresentable instead of documenting it.

Validation runs between the two for the same reason. A malformed message must not claim an idempotency key or collect a cached answer, and an unauthorized caller should not learn from a validation message whether a resource exists.

Shortcuts run before pre-handlers for a different reason. A message that is about to be skipped should not run the enrichment it is about to skip. A shortcut that needs prepared state resolves it from the container.

### Guard Contracts

| Contract | For |
| --- | --- |
| `ICommandGuard<TCommand>` | Any command, whether or not it produces a result |
| `IQueryGuard<TQuery>` | Any query, including a stream query |
| `IEventGuard<TEvent>` | An event |

One contract covers every message, because a refusal never returns the value the handler would have produced. When you hand back a failed result object instead of raising, that mapping lives in a [refusal mapper](#refusal-mappers) rather than in each guard.

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Pipeline/RejectSelfApproval.cs#pipeline-command-guard -->
```csharp
namespace LiteBus.Samples.Documentation.Pipeline;

/// <summary>
///     Refuses a refund that the requester approved themselves.
/// </summary>
public sealed class RejectSelfApproval : ICommandGuard<ApproveRefundCommand>
{
    /// <inheritdoc />
    public Task<Verdict> DecideAsync(ApproveRefundCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return Task.FromResult(command.ApproverId == command.RequesterId
            ? Verdict.Deny("the approver is the requester", code: "SELF_APPROVAL")
            : Verdict.Allow);
    }
}
```

A refusal always carries a reason and may carry a code, which a refusal mapper can switch on without parsing prose. The stage stops at the first refusal, because one reason is enough for a caller who may not proceed.

`LiteBusMessageDeniedException` does **not** reach error handlers. An error handler exists to recover from faults, and letting it see a refusal would let it undo one. The mediation still reports `Denied`, so the completion stage records it. The exception carries `DeniedBy` with the concrete guard or shortcut type, and its message names that handler.

### Validator Contracts

| Contract | For |
| --- | --- |
| `ICommandValidator<TCommand>` | Any command |
| `IQueryValidator<TQuery>` | Any query, including a stream query |
| `IEventValidator<TEvent>` | An event |

```csharp
public sealed class TransferValidator : ICommandValidator<TransferCommand>
{
    public Task<Validity> ValidateAsync(
        TransferCommand command,
        CancellationToken cancellationToken = default)
    {
        var failures = new List<ValidationFailure>();

        if (command.Amount <= 0)
        {
            failures.Add(new ValidationFailure(
                "the amount must be positive",
                nameof(command.Amount),
                "AMOUNT_NOT_POSITIVE"));
        }

        if (string.IsNullOrWhiteSpace(command.Reference))
        {
            failures.Add(new ValidationFailure(
                "the reference must be supplied",
                nameof(command.Reference)));
        }

        return Task.FromResult(Validity.Invalid(failures));
    }
}
```

`Validity.Invalid(failures)` with an empty sequence is `Validity.Valid`, so a validator that finds nothing wrong needs no branch.

This is the one stage that does not stop at the first decision. Every validator runs, global and specific, and the stage gathers their failures into one result. A caller fixing a malformed message should not discover its problems one round trip at a time. Guards stop at the first refusal for the opposite reason. One reason is enough, and listing the rest would tell an unauthorized caller more than they should learn.

The failures reach the caller on `LiteBusMessageInvalidException.Failures`, and the mediation reports `MediationOutcome.Invalid`. Like a denial, an invalid message is a decision rather than a fault, so error handlers do not see it. It stays apart from `Denied` so malformed input stays out of the list a security review reads. The exception carries `RejectedBy` with the concrete validator type, and its message names that validator.

### Shortcut Contracts

| Contract | For |
| --- | --- |
| `ICommandShortcut<TCommand>` | A command that produces no result |
| `ICommandShortcut<TCommand, TCommandResult>` | A command that produces a result |
| `IQueryShortcut<TQuery, TQueryResult>` | A query |
| `IStreamQueryShortcut<TQuery, TQueryResult>` | A stream query |
| `IEventShortcut<TEvent>` | An event |

A shortcut over a message that produces a result returns `Shortcut<TResult>`, so the compiler checks the value you supply:

```csharp
public sealed class ServeProductFromCache : IQueryShortcut<GetProductQuery, ProductView>
{
    public async Task<Shortcut<ProductView>> TryAnswerAsync(
        GetProductQuery query,
        CancellationToken cancellationToken = default)
    {
        var cached = await _cache.TryGetAsync(query.ProductId, cancellationToken);

        return cached is null
            ? Shortcut<ProductView>.None
            : Shortcut<ProductView>.Answer(cached, "served from cache");
    }
}
```

For a stream query the answer is typed over `IAsyncEnumerable<TResult>`, so answering yields that stream instead of the handler. A shortcut that leaves the caller with nothing to enumerate answers with an empty sequence:

```csharp
return Shortcut<IAsyncEnumerable<Product>>.Answer(AsyncEnumerable.Empty<Product>(), "nothing to stream");
```

A shortcut may also deny, when the refusal can only be decided at the shortcut stage. The shipped idempotency shortcut denies a command whose key another delivery still holds, because the claim can only be made after guards and validators have run:

```csharp
return Shortcut.Deny("the command is still being applied by another delivery", "idempotency.in-flight");
```

A shortcut denial ends the mediation exactly as a guard denial does. `TrySendAsync` reports `Denied`, and `SendAsync` raises `LiteBusMessageDeniedException` naming the shortcut in `DeniedBy`. Completion handlers observe `Denied`, error handlers do not run, and a registered refusal mapper applies. Anything a guard could decide belongs to a guard, which runs first.

### Refusal Mappers

By default a refusal reaches the caller as `LiteBusMessageDeniedException` or `LiteBusMessageInvalidException`, because a method that must return a value has nothing to return. When you model failure as a value, register a mapper instead:

```csharp
public sealed class ResultRefusalMapper : ICommandRefusalMapper<ICommand, Result>
{
    public Result Map(ICommand command, Refusal refusal) => refusal.Outcome switch
    {
        MediationOutcome.Denied  => Result.Forbidden(refusal.Code, refusal.Reason),
        MediationOutcome.Invalid => Result.Invalid(refusal.Reason),
        _                      => Result.Failure(refusal.Reason)
    };
}
```

One registration against `ICommand` covers every command producing that result type. The mapping lives in one place rather than in each guard, which is why a guard supplies only the reason and the code it knows. A mapper registered against a concrete message wins over one registered against a base type. Registering two mappers at the same level is a configuration error. The pipeline does not resolve the tie by assembly scan order.

Mapping is synchronous and must stay pure. It runs on the refusal path, where calling a database is exactly what the decision avoided.

| Contract | For |
| --- | --- |
| `ICommandRefusalMapper<TCommand, TCommandResult>` | A command that produces a result |
| `IQueryRefusalMapper<TQuery, TQueryResult>` | A query |
| `IStreamQueryRefusalMapper<TQuery, TQueryResult>` | A stream query |

The stream mapper is typed over `IAsyncEnumerable<TQueryResult>`, because the value a stream query produces is the stream itself. Returning an empty sequence hands the caller a refusal it enumerates as no items. Without a mapper the refusal reaches the caller as an exception instead. Events have no mapper. An event produces no result, so there is no value a mapper could return, and a refusal there always raises.

### The Rules

- Everything after the stage that stopped the pipeline **does not run**: later decision stages, every pre-handler, the main handler, and every post-handler.
- The reason reaches completion handlers as `MessageCompletionContext.Reason`, and an audit trail as the reason on the record. Without a reason, an answered mediation leaves no explanation anywhere, because it reaches neither post-handlers nor error handlers. A denial always has one.
- For a message with a result type, an answering shortcut must supply a result. Using the untyped shortcut contract there throws `LiteBusConfigurationException` naming the typed contract to use instead. Because `ICommand<TResult>` derives from `ICommand`, the untyped contract compiles, so analyzer rule `LB1019` reports the declaration at build time. Guards and validators have no equivalent trap, because neither owes the caller a result. A denial has none either. It carries no result and is resolved through a mapper, so denying a result message is safe through either contract. Direct registration of the untyped contract on a result message is still rejected, because the contract cannot answer there.
- Error handlers do not run. Stopping is a decision, not a failure.
- A message that produces no result, and any event, has nothing a refusal mapper could return, so a refusal there always raises.

Deciding is a **capability**, which is why it lives in its own contracts. A plain `ICommandPreHandler<TCommand>` cannot stop the pipeline, so a pre-handler cannot skip the work by accident.

An event guard needs care. An event is a fact that already happened, so denying one is rarely meaningful. The useful case is `IEventShortcut<TEvent>`, which skips the reactions to an event this process already handled. To select handlers rather than stop the broadcast, use [Handler Filtering](handler-filtering.md).

### What Each Axis Offers

The three axes do not carry identical contracts, and the gaps are deliberate:

| | Command | Query | Event |
| --- | --- | --- | --- |
| Guard | yes | yes | yes |
| Validator | yes | yes | yes |
| Shortcut | `ICommandShortcut<T>` and `ICommandShortcut<T, TResult>` | `IQueryShortcut<T, TResult>` and `IStreamQueryShortcut<T, TResult>` | `IEventShortcut<T>` |
| Refusal mapper | yes | yes, including the stream form | no |
| Completion handler | yes | yes | yes |
| Auditing (`ForCommands`, `ForQueries`, `ForEvents` on `AddAuditing`) | yes | yes | yes, one record per publish |

One rule produces every gap in that table: **a contract that names a result exists only where the axis has one.** A query always produces a result, so it has no untyped shortcut. An event never produces one, so it has no typed shortcut and no refusal mapper. There is no value a mapper could return, and a denied event raises instead.

A new axis follows that rule rather than copying whichever axis it most resembles.

## Refusal as a Value

The ordinary mediator methods convert a denial and a validation failure to `LiteBusMessageDeniedException` and `LiteBusMessageInvalidException`, which leaves an HTTP endpoint catching an exception to produce a 403 or a validation problem response. The `Try` methods return the same ending as a value instead:

```csharp
Task<MediationResult> TrySendAsync(
    ICommand command,
    CommandMediationSettings? commandMediationSettings = null,
    CancellationToken cancellationToken = default);

Task<MediationResult<TCommandResult>> TrySendAsync<TCommandResult>(
    ICommand<TCommandResult> command,
    CommandMediationSettings? commandMediationSettings = null,
    CancellationToken cancellationToken = default);

Task<MediationResult<TQueryResult>> TryQueryAsync<TQueryResult>(
    IQuery<TQueryResult> query,
    QueryMediationSettings? queryMediationSettings = null,
    CancellationToken cancellationToken = default);
```

```csharp
var result = await commandMediator.TrySendAsync(command, cancellationToken: cancellationToken);

if (result.IsDenied)
{
    return Results.Forbid();
}

if (result.IsInvalid)
{
    return Results.ValidationProblem(result.Failures
        .GroupBy(failure => failure.Member ?? string.Empty)
        .ToDictionary(group => group.Key, group => group.Select(f => f.Message).ToArray()));
}
```

| Member | Meaning |
| --- | --- |
| `Outcome` | How the mediation ended. |
| `Reason` | Why the pipeline stopped, or `null` when nothing stopped it. |
| `Code` | The machine-readable code the decision supplied, or `null` when it supplied none. Switch on this rather than matching the reason. |
| `Failures` | Every failure the validator stage collected, or an empty list for any other outcome. |
| `IsSuccess` | `true` for `Succeeded` and `Answered`: an answered message succeeded, because the work had already been applied. |
| `Value`, `HasValue` | On `MediationResult<TMessageResult>`: the value the caller receives, and whether one was produced. Test `HasValue` before reading `Value`, because a refusal produces none. |

A genuine fault still throws. A database timeout is not something a boundary branches on, so the line stays where the pipeline draws it: a decision is a value, a fault is an exception.

A refusal that reaches the `Try` method from further away is reported the same way. When a handler sends a command its guard denies and lets the `LiteBusMessageDeniedException` escape, or throws `LiteBusMessageDeniedException` or `LiteBusMessageInvalidException` itself, the result is `Denied` or `Invalid` with the reason, code, and failures the exception carries, and no value.

When a refusal mapper is registered, the mapped value arrives in `Value` alongside a denied outcome, so an application that models failure in its own result type sees both its value and the framework classification. This is not a replacement for a mapper. A mapper is for an application whose own result type models failure on every call, while `MediationResult` is for a caller that wants the framework answer and needs no type of its own.

### Evaluating Without Performing

`EvaluateAsync` asks what the guard and validator stages would say about a message, without performing it:

```csharp
Task<MediationDecision> EvaluateAsync(
    ICommand command,
    CommandMediationSettings? commandMediationSettings = null,
    CancellationToken cancellationToken = default);

Task<MediationDecision> EvaluateAsync(
    IQuery query,
    QueryMediationSettings? queryMediationSettings = null,
    CancellationToken cancellationToken = default);
```

```csharp
var decision = await commandMediator.EvaluateAsync(command, cancellationToken: cancellationToken);

approveButton.Visible = decision.IsAllowed;
```

`IsAllowed` reports that nothing objected, `IsDenied` that a guard would refuse, and `IsInvalid` that a validator would report the message malformed. `Outcome` carries only those three endings, because nothing was performed.

Evaluation runs guards and validators only. It deliberately never runs shortcuts or pre-handlers, because those act rather than decide. The shipped idempotency shortcut claims a key, so evaluating a page full of controls would claim keys for commands nobody submitted, and a cache shortcut would warm entries for reads nobody made. A message reported as permitted may still be answered from a cache when it is actually sent.

That puts one obligation on a guard. It must be free of effects a caller would not want from a "may I" question. Loading an aggregate inside a guard to reach a verdict is acceptable, but the load happens on every evaluation. When the load is expensive, check the execution context data store before loading.

## Inspecting the Plan

`IMessageReader.Explain` reads everything registered for one message out of the registry, in the order the pipeline runs it:

```csharp
var plan = provider.GetRequiredService<IMessageReader>().Explain(typeof(ProcessPaymentCommand));
Console.WriteLine(plan);
```

Illustrative output:

```text
ProcessPaymentCommand
  guard               0  RequireSecondApproverGuard
  shortcut            0  SkipAppliedPaymentShortcut
  main                0  ProcessPaymentCommandHandler
  post                0  PublishPaymentProcessed
  completion  2000100  CommitUnitOfWork
```

`MessagePipelinePlan` carries the message type, the result type the message declares, and one `MessagePipelineStep` per handler. Each step names the stage, the priority that orders it inside the stage, the handler type, the closed contract the pipeline dispatches through, whether the handler was registered for a base type (`IsIndirect`), and whether the registry closed an open generic over the message (`IsClosedOpenGeneric`). A message with nothing registered produces a plan with no steps.

Tags are not applied. The plan describes what is registered. A mediation that filters by tag runs a subset of it. Call `Explain` from a unit test, a startup log line, or a management endpoint. It is for tests and diagnostics, not the hot path.

## Mediation Telemetry

Mediation records one span per message and a duration histogram, an outcome counter, and a decision counter through the `LiteBus.Mediation` activity source and meter. `MessageModuleBuilder.UseTelemetry` controls what is recorded:

```csharp
liteBus.AddMessaging(messaging => messaging.UseTelemetry(new MediationTelemetryOptions
{
    StageSpans = true,
    StageMetrics = true
}));
```

| Option | Default | Records |
| --- | --- | --- |
| `Spans` | `true` | One span per mediation, named `mediate {MessageType}`. |
| `Metrics` | `true` | The duration histogram, the outcome counter, and the decision counter. |
| `StageSpans` | `false` | A child span per pre stage. Opt-in, because mediation volume is orders of magnitude above durable-processing volume. |
| `StageMetrics` | `false` | Per-stage durations. Opt-in for the same reason: one measurement per stage per message is four to five times the instrument traffic of one per message. |

`MediationTelemetryOptions.Disabled` records nothing, for a benchmark or a host that exports the same measurements through its own instrumentation. Instruments with no listener record nothing whatever is configured here, so register the source and the meter with an exporter through `LiteBus.Messaging.Extensions.OpenTelemetry`:

```csharp
builder.Services.AddOpenTelemetry()
    .WithTracing(t => t.AddLiteBusMediationInstrumentation())
    .WithMetrics(m => m.AddLiteBusMediationMetrics());
```

Only a `Failed` outcome sets the error span status. Denials and validation refusals keep a success status so error views show faults only. The instrument names are public constants on `LiteBusMediationTelemetry` and the full meter table appears in [Architecture](../architecture/README.md).

## Suppressing Post-Handlers

A shortcut skips the work. Once the work has happened there is nothing left to skip, but a handler can still stop the reactions to it. An idempotent command that detects it already ran should return the existing result without triggering the post-handler that publishes its domain events:

```csharp
public Task HandleAsync(ProcessPaymentCommand message, CancellationToken cancellationToken = default)
{
    if (_ledger.AlreadyProcessed(message.PaymentId))
    {
        AmbientExecutionContext.Current.SuppressPostHandlers();
        return Task.CompletedTask;
    }

    // ...
}
```

Suppression differs from a pre-stage decision in three ways:

- It does **not** stop the calling handler. Everything after the call still runs, so there is no hidden control flow.
- You can call it from the main handler or from a post-handler, in which case the remaining post-handlers are skipped.
- The mediation still reports `MediationOutcome.Succeeded`, because the main handler ran.

That last point is the invariant to remember. **`Answered`, `Denied`, and `Invalid` mean the main handler never ran.** Reporting any of them for a suppressed post-handler chain would tell an audit trail that a command was refused when it actually took effect.

## Cancellation

Each handler method receives a `CancellationToken`. The token you pass to `SendAsync`, `QueryAsync`, or `PublishAsync` is the same token exposed as `AmbientExecutionContext.Current.CancellationToken`, so a handler without the token parameter can still observe it. Honor the token in any I/O or loop. LiteBus does not forcibly interrupt a running handler.

The token is a signal from the caller and the environment flowing inward. The client disconnected, a timeout elapsed, or the host is draining. It is not how a handler refuses a message. A refusal is a decision the pipeline makes and flows outward, which is why it belongs to a guard and reports `Denied`. Keeping the two apart lets an audit trail separate "the actor was not permitted" from "the client hung up". That separation is why the completion stage is not cancellable.

## Sharing State Across Stages

Handlers in one mediation share an execution context. Use `AmbientExecutionContext.Current.Data` to pass a typed value forward, such as an aggregate a guard loaded to make its decision, and `Items` for string-keyed state such as a timer started in a pre-handler and stopped in a post-handler. [Execution Context](execution-context.md) covers the context in full.

## Completion: Observing How Mediation Ended

A completion handler runs in a `finally`, inside the ambient execution scope, after post-handlers on the success path and after error handlers on the failure path. It runs exactly once per mediation, whatever happened:

```csharp
public sealed class RecordCommandOutcome : ICommandCompletionHandler
{
    public Task HandleCompletionAsync(
        MessageCompletionContext<ICommand> context,
        CancellationToken cancellationToken)
    {
        // context.Outcome is Succeeded, Answered, Denied, Invalid, Failed, or Canceled.
        // context.Exception, context.Reason, context.Duration, and context.MessageResult carry the detail.
        return Task.CompletedTask;
    }
}
```

`MediationOutcome` names the six states a message can end in:

| Outcome | When |
| --- | --- |
| `Succeeded` | The main handler and every post-handler ran without throwing |
| `Answered` | A shortcut answered without the handler, because the result was already known |
| `Denied` | A guard or a shortcut refused the message, carrying a reason |
| `Invalid` | A validator reported the message malformed, carrying its failures |
| `Failed` | The pipeline raised an exception other than cancellation or a refusal |
| `Canceled` | The mediation cancellation token was observed |

`Faulted` is shorthand for `Failed` or `Canceled`. A refusal is not a fault even when it reaches the caller as `LiteBusMessageDeniedException` or `LiteBusMessageInvalidException`, because it is a decision.

Three rules matter when you write one:

- **A completion handler observes; it cannot change the outcome.** The context is read-only, and the value the caller receives is already decided.
- **The stage is not cancellable.** Handlers receive `CancellationToken.None`, because the ending already happened and handing the stage the token that fired would stop it recording exactly the cancellations it exists to record. Apply your own deadline if a handler needs one.
- **A completion handler that throws while an exception is already ending the mediation cannot replace it.** The fault is attached to the original exception under `MediationExceptionData.SuppressedCompletionFaults`, as an `IReadOnlyList<Exception>`, so nothing is lost. When no exception is ending the mediation, the fault propagates normally.

Register a handler for one message type with `ICommandCompletionHandler<TCommand>`, `IQueryCompletionHandler<TQuery>`, or `IEventCompletionHandler<TEvent>`. For a message that produces a result, the two-parameter form such as `ICommandCompletionHandler<TCommand, TCommandResult>` passes the result with its declared type. Register for every message on an axis with the non-generic `ICommandCompletionHandler`, `IQueryCompletionHandler`, or `IEventCompletionHandler`.

For streams, completion runs when the enumerator is disposed. A consumer who calls a stream query and never enumerates the result produces no completion record. That is inherent to iterators, and worth knowing if you audit reads. A stream supplied by a refusal mapper is enumerated through the same runner as the handler's stream, so a fault in it is offered to the error stage like any other stream fault. The ambient scope wraps every advance.

### Declaring Audit Metadata

A completion handler observes how the mediation ended, and the audit record writer turns that ending into a stored record. The message states what the record carries through an audit definition: the action identity with its category and target kind, plus a selector that reads the target identifier off the message. Passing the category and target kind as arguments keeps the target selector chainable without a `with` expression:

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Auditing/CancelOrderCommandAuditDefinition.cs#audit-definition-with-target -->
```csharp
namespace LiteBus.Samples.Documentation.Auditing;

/// <summary>
///     Declares the audit record written when an order is cancelled.
/// </summary>
public sealed class CancelOrderCommandAuditDefinition : IAuditDefinition<CancelOrderCommand>
{
    /// <inheritdoc />
    public AuditDeclaration Audit =>
        AuditDeclaration.Audited("orders.cancel-order", category: "money", targetKind: "order")
            .WithTargetFrom<CancelOrderCommand>(command => command.OrderId.ToString());
}
```

## Next

Read [Validation](validation.md) for the validator stage in full, [Execution Context](execution-context.md) to share state and override results, and [Handler Priority](handler-priority.md) to order handlers within a stage.
