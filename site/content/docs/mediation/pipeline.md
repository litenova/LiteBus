# The Handler Pipeline

Every message runs nine pipeline stages in a fixed order, from guards through completion handlers. This page gives the stage order, the context loader stage, the handler priority bands, and the plan inspection you use to place each handler.

Prerequisites: [Core Mediation](README.md) and [Commands](commands.md).

## Why and When to Use

You place each contract in one stage so the pipeline can guarantee what runs before it. Authorization runs before validation, validation before a cache answer, and a cache answer before any handler prepares state. If all of those checks lived in one stage, a global cache handler would run before a message-specific authorization guard and answer a caller the guard would have refused. Priorities cannot repair that order, because priority orders handlers inside a stage and never moves a stage.

Use this page when you register a guard, validator, shortcut, pre-handler, context loader, post-handler, error handler, or completion handler and need its position. Do not use priority values to reorder stages. When a check must run at a different point, move the check to the contract for that point.

## The Nine Stages

For one message, mediation runs these stages in this order:

1. **Guards** (`ICommandGuard<TCommand>`, `IQueryGuard<TQuery>`, `IEventGuard<TEvent>`) decide whether the message may proceed. A guard returns a `Verdict`, stops at the first refusal, and reports `Denied`.
2. **Validators** (`ICommandValidator<TCommand>`, `IQueryValidator<TQuery>`, `IEventValidator<TEvent>`) decide whether the message is well-formed. Every validator runs, failures collect into one `Validity` answer, and the stage reports `Invalid`.
3. **Shortcuts** (`ICommandShortcut<TCommand>`, `ICommandShortcut<TCommand, TCommandResult>`, `IQueryShortcut<TQuery, TQueryResult>`, `IStreamQueryShortcut<TQuery, TQueryResult>`, `IEventShortcut<TEvent>`) decide whether the answer already exists. An answer reports `Answered` and skips the main handler, and a denial reports `Denied` when the refusal can only be decided at this stage.
4. **Pre-handlers** prepare a message that is going to be handled. Returning cannot stop the pipeline, and throwing stops it and routes to error handlers.
5. **Context loaders** at `PreStage.ContextLoad` load shared state once per mediation, after pre-handlers and after unit-of-work start and hold acquisition. Returning cannot stop the pipeline, throwing faults it, and loaders never run during `EvaluateAsync`.
6. **Main handler** does the work. A command, query, or direct message resolves to exactly one handler, and an event runs every matching handler.
7. **Post-handlers** react to success after the main handler returns. They receive the message and the result, and they never run on a refusal or a fault.
8. **Error handlers** run only when an earlier stage throws. They receive the message, any partial result, and the exception, and they recover the mediation only by marking the error handled.
9. **Completion handlers** run on every path, exactly once, in a `finally` block. They observe the outcome, the reason, the exception, and the duration, and they cannot change the outcome.

```text
Message
  |
  v
Guards -------- deny ------------> Denied --------+
  |                                                |
  v                                                |
Validators ---- invalid ---------> Invalid -------+
  |                                                |
  v                                                |
Shortcuts ----- answer ----------> Answered ------+
  |     \----- deny -------------> Denied ---------+
  v                                                v
Pre-handlers -> Context loaders -> Main handler -> Post-handlers -> Result
  |                 |                   |               |
  +-----------------+-------------------+-- throws -----+
                                        v
                                Error handlers
                                  |           |
                       handled    |           | unhandled
                                  v           v
                              Completion handlers (every path, once)
```

When a guard, validator, or shortcut decides, mediation skips every later stage, the main handler, post-handlers, and error handlers, and still runs completion handlers. Only the completion stage observes every ending, so you put anything that must know how a mediation ended (an audit record, a metric, a unit-of-work commit decision) in that stage and nowhere else.

## Guards Before Validators and Shortcuts

A refund approval needs an approver and a requester before any guard can compare them:

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Pipeline/ApproveRefundCommand.cs#pipeline-command -->
```csharp
/// <summary>
///     Requests approval of a customer refund.
/// </summary>
/// <param name="ApproverId">The identifier of the approver.</param>
/// <param name="RequesterId">The identifier of the requester.</param>
public sealed record ApproveRefundCommand(Guid ApproverId, Guid RequesterId) : ICommand;
```

The guard returns `Verdict.Deny` with a reason and a machine-readable code when the approver is the requester:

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

A denied message reaches completion handlers as `Denied` with the reason and code, reaches the caller as `LiteBusMessageDeniedException` on `SendAsync` or as a `MediationResult` value on `TrySendAsync`, and never reaches error handlers. [Decisions and Refusals](decisions-and-refusals.md) covers verdicts, validity values, shortcut answers, and refusal mappers in full.

## Global and Message-Specific Order

You register a handler against the concrete message type (direct, or specific) or against a base type or interface the message implements (indirect, or global). The two groups run in a fixed order around the main handler:

| Stage | Order |
| --- | --- |
| Guards | Global first, then specific; stops at first refusal |
| Validators | Global first, then specific; every validator runs |
| Shortcuts | Global first, then specific |
| Pre-handlers | Global first, then specific |
| Context loaders | Global first, then specific; never in `EvaluateAsync` |
| Main handler | The handler or handlers for the message |
| Post-handlers | Specific first, then global |
| Error handlers | Global first, then specific |
| Completion handlers | Priority order only, both groups merged |

Within each group, handlers run in ascending `[HandlerPriority]` order and `0` is the default priority. Registration order breaks ties. The asymmetry between pre-handlers and post-handlers is deliberate: a global pre-handler runs before message-specific preparation, and a global post-handler runs after message-specific reactions, so cross-cutting concerns wrap message-specific ones on both sides. The completion stage merges both groups into one collection sorted by priority, with registration order breaking ties, because completion handlers observe an ending rather than wrap the handler.

## Context Loaders

Register a context loader when several handlers, or a parameter-pure main handler, need the same state loaded once per mediation. The loader runs after parsers, pre-handlers, unit-of-work start, and hold acquisition, so it reads inside the active unit of work and under the declared holds. It returns the loaded value, and the pipeline stores that value on the execution context under `LoadedContext<TContext>`. A handler takes the scoped `IMessageContext<TContext>` carrier through its constructor and reads `Value`, with no change to its handler signature.

| Contract | Scope |
| --- | --- |
| `IMessageContextLoader<TMessage, TContext>` | Any message; `LoadAsync` returns `Task<TContext>` |
| `ICommandContextLoader<TCommand, TContext>` | Commands |
| `IQueryContextLoader<TQuery, TContext>` | Queries |
| `IEventContextLoader<TEvent, TContext>` | Events |

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Policies/OrderPolicyAndDurableSnippets.cs#context-loader-and-try-send -->
```csharp
public sealed record LoadedOrder(Guid OrderId, string Status, decimal TotalAmount);

public sealed class RefundOrderContextLoader : ICommandContextLoader<RefundOrder, LoadedOrder?>
{
    private readonly IOrderReadStore _orders;

    public RefundOrderContextLoader(IOrderReadStore orders) => _orders = orders;

    public async Task<LoadedOrder?> LoadAsync(
        RefundOrder command,
        CancellationToken cancellationToken = default)
    {
        var summary = await _orders.FindAsync(command.OrderId, cancellationToken).ConfigureAwait(false);
        return summary is null
            ? null
            : new LoadedOrder(summary.OrderId, summary.Status, summary.TotalAmount);
    }
}

public static class DecisionUsage
{
    public static async Task<bool> CanShowRefundButtonAsync(
        ICommandMediator commands,
        Guid orderId,
        decimal amount,
        CancellationToken cancellationToken)
    {
        var decision = await commands.EvaluateAsync(new RefundOrder(orderId, amount, "preview"), cancellationToken: cancellationToken).ConfigureAwait(false);
        return decision.IsAllowed;
    }

    public static Task<MediationResult<Guid>> TryRefundAsync(
        ICommandMediator commands,
        RefundOrder command,
        CancellationToken cancellationToken)
        => commands.TrySendAsync(command, cancellationToken: cancellationToken);
}
```

A loader cannot stop the pipeline by returning, by design: deciding whether the work happens belongs to guards, validators, and shortcuts. A loader that finds no state to load returns a context that carries that fact for downstream handlers to branch on, and a loader that throws faults the mediation through error handlers and fault refusal classification. Loaders do not run during `EvaluateAsync`, because evaluation asks a question and must not load state for work nobody submitted.

Composition requires exactly one matching loader for every `IMessageContext<TContext>` a registered handler injects, covering the handler message type directly, through a base type, or through a marker interface. Zero loaders, or two loaders for one `(TMessage, TContext)` pair, fail composition with `PipelineContractException`. The analyzers report the same wiring at compile time: `LB1033` for a handler that injects `IMessageContext<TContext>` with no matching loader in the compilation, and `LB1034` for more than one loader matching the same pair.

## Handler Priority Bands

`[HandlerPriority]` orders handlers inside one stage. It applies to every stage that runs more than one handler, including event main handlers, where handlers at one priority form a group. LiteBus ships its own pipeline handlers, such as authorization and tenancy guards, hold handlers, persistence writers, and audit writers, and it reserves a window of priority values for them:

| Constant | Value | Used by |
| --- | --- | --- |
| `Default` | `0` | Any handler with no `[HandlerPriority]` |
| `ReservedFloor` | `1_000_000` | Lowest value reserved for LiteBus |
| `Authorization` | `ReservedFloor + 10` | Authorization guard |
| `Tenancy` | `ReservedFloor + 20` | Tenancy guard |
| `Persistence` | `ReservedFloor + 100` | Handlers that persist state |
| `Observability` | `ReservedFloor + 200` | Handlers that observe and record |
| `HoldAcquire` | `ReservedFloor + 300` | Hold acquisition pre-handler |
| `ReservedCeiling` | `2_000_000` | First value above the reserved window |
| `UnitOfWork` | `ReservedCeiling + 100` | Application unit-of-work commit |
| `HoldRelease` | `UnitOfWork + 100` | Hold release completion handler |

Application handlers belong below `ReservedFloor` or at or above `ReservedCeiling`. Nothing inside the window belongs to your code, and an analyzer warns on a priority inside the window. `Persistence` and `Observability` may reorder relative to each other between releases; the floor and the ceiling stay stable, so both application bands stay stable. The band from `ReservedCeiling` up to `UnitOfWork` holds application infrastructure that must run after every LiteBus handler and still before the commit, such as a handler that flushes a buffered projection the same commit writes.

Because handlers run in ascending order and an unannotated handler sits at `0`, your handlers run before LiteBus handlers by default. To run after every LiteBus handler, use the band at or above the ceiling. You normally write no handler at `UnitOfWork`: `UseUnitOfWork<TUnitOfWork>()` on the command or query builder registers a completion handler at that priority, and it commits only on a succeeded or answered outcome. Name your own bands in your own constants class, leave gaps between values for later insertions, and apply priority only where a specific order is required for correctness.

## Post-Handlers: Replace the Result, Suppress the Rest

A post-handler runs only after the main handler returns, and before completion handlers, hence before a unit-of-work commit at `UnitOfWork`. That position fits a reaction on the successful path that must run inside the transaction, such as publishing domain events an aggregate raised or enqueueing an outbox message. The commit itself does not belong in a post-handler: a post-handler never runs when the main handler throws, so a commit there cannot decide anything about a failure. Commit from a completion handler at `UnitOfWork` and gate it on the completion outcome.

A post-handler can replace the value the caller receives by setting `MessageResult` on the execution context. The replacement must be a value of the declared result type, because mediation casts it to that type before returning it:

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
    private readonly IExecutionContext _executionContext;

    public TrimProductNamePostHandler(IExecutionContext executionContext)
    {
        ArgumentNullException.ThrowIfNull(executionContext);

        _executionContext = executionContext;
    }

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

When the main handler detects work that already happened, it can suppress the reactions instead of answering early. `SuppressPostHandlers()` stops the post-handlers that have not run yet, and it changes nothing else: code after the call still runs in the handler, completion handlers still observe `Succeeded`, and an audit trail records a successful mediation. Suppression differs from a shortcut answer in that last point. `Answered`, `Denied`, and `Invalid` mean the main handler never ran, and reporting any of them after the handler ran would misstate the mediation.

```csharp
public sealed class ProcessPaymentHandler : ICommandHandler<ProcessPaymentCommand>
{
    private readonly IExecutionContext _executionContext;
    private readonly IPaymentLedger _ledger;

    public ProcessPaymentHandler(IExecutionContext executionContext, IPaymentLedger ledger)
    {
        _executionContext = executionContext;
        _ledger = ledger;
    }

    public async Task HandleAsync(ProcessPaymentCommand message, CancellationToken cancellationToken = default)
    {
        if (await _ledger.AlreadyProcessedAsync(message.PaymentId, cancellationToken).ConfigureAwait(false))
        {
            _executionContext.SuppressPostHandlers();
            return;
        }

        await _ledger.ApplyAsync(message, cancellationToken).ConfigureAwait(false);
    }
}
```

## Error Handlers and Cancellation

When a stage throws, error handlers run in global-then-specific order and receive a `MessageErrorContext<TMessage, TResult>` with the message, any partial result, and the exception. A handler that only records the failure leaves the outcome unhandled, and LiteBus rethrows the original exception with its stack trace preserved. A handler recovers by setting the outcome to handled; on a result-producing message it also sets the handled result to the fallback value the caller receives, and without a usable handled result the caller receives the default value for the result type. A missing handler, an ambiguous handler, a refusal, a cancellation, and a classified fault refusal bypass the error stage. Completion handlers still run and observe `Failed`, or `Canceled` for a cancellation, including when an error handler recovered the fault.

Each handler method receives a `CancellationToken`, and the token you pass to `SendAsync`, `QueryAsync`, `PublishAsync`, or `MediateAsync` is the same token the execution context exposes to handlers that take no token parameter. Honor the token in any I/O or loop. LiteBus does not forcibly interrupt a running handler, and cancellation is a signal from the caller flowing inward (a disconnected client, an elapsed timeout, a draining host), not a refusal flowing outward. Completion handlers receive `CancellationToken.None`, because the ending already happened and handing the stage the fired token would stop it recording the very cancellation it exists to record. Apply your own deadline inside a completion handler that needs one.

## Inspect the Plan

`IMessageReader.Explain` lists everything registered for one message type in run order, including indirect registrations and open generics closed over the message. Call it from a unit test, a startup log line, or a management endpoint. It describes registrations without applying mediation tags, so a tagged mediation runs a subset of the plan.

```csharp
public static void PrintApproveRefundPlan(IServiceProvider provider)
{
    var plan = provider.GetRequiredService<IMessageReader>().Explain(typeof(ApproveRefundCommand));

    foreach (var step in plan.Steps)
    {
        Console.WriteLine($"{step.Stage} {step.HandlerType.Name} indirect={step.IsIndirect}");
    }
}
```

`MessagePipelinePlan` carries `MessageType`, the declared `MessageResultType`, and one `MessagePipelineStep` per handler. Each step names the stage, the priority that orders it inside the stage, the handler type, the closed contract the pipeline dispatches through, whether the handler was registered for a base type or interface (`IsIndirect`), and whether the registry closed an open generic over the message (`IsClosedOpenGeneric`). A message with nothing registered produces a plan with no steps.

## Next

- [Decisions and Refusals](decisions-and-refusals.md) -- verdicts, validity values, shortcut answers, and refusal mappers.
- [Validation and Inbound Parsing](validation.md) -- the validator stage and parsers in full.
- [Execution Context and Identity](execution-context.md) -- shared state, result replacement, and post-handler suppression.
- [Auditing](../policies/auditing.md) -- completion handlers that write the audit record at `Observability`.
