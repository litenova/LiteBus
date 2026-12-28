# Decisions and Refusals

Guards, validators, and shortcuts end a mediation by returning a decision that LiteBus reports as a typed outcome. This page covers the three contracts, the `Try` and `Evaluate` methods that expose decisions as values, refusal mappers, and fault refusal classifiers.

Prerequisites: [The Handler Pipeline](pipeline.md) and [Commands](commands.md).

## Why and When to Use

Three questions end a mediation before the main handler runs, and each question belongs to a different reader. Whether the caller may act is a security decision. Whether the message is well-formed is an input problem the caller can fix. Whether the work already happened is neither, because nothing went wrong. LiteBus keeps the three answers in separate contracts and separate outcomes (`Denied`, `Invalid`, `Answered`) so an audit trail, a security review, and an HTTP problem response each read the list meant for them.

| Question | Contract | Outcome |
| --- | --- | --- |
| May this happen? | Guard returns `Verdict` | `Denied` |
| Is this well-formed? | Validator returns `Validity` | `Invalid` |
| Is this already answered? | Shortcut returns `Shortcut` | `Answered` |

Choose a guard when the answer depends on the caller, the tenant, or committed state. Choose a validator when the same message would be wrong no matter who sends it. Choose a shortcut when a cached answer or a completed operation makes the handler unnecessary. Do not stop the pipeline from a pre-handler: a pre-handler prepares a message that will be handled, returns without effect on the outcome, and faults the mediation only by throwing. A thrown exception is a fault, not a decision, and it reaches error handlers where a decision never goes.

## Guards Return a Verdict

The guard contracts are `ICommandGuard<TCommand>`, `IQueryGuard<TQuery>`, and `IEventGuard<TEvent>`, each deriving from `IMessageGuard<TMessage>`. `DecideAsync` returns `Task<Verdict>`. `Verdict.Allow` is the default value and permits the message. `Verdict.Deny(reason, code)` refuses it: the reason is prose written for a person, the code is a machine-readable value a refusal mapper or a metric can switch on, and a denial always carries a reason. One guard contract covers every message, because a refusal never returns the value the handler would have produced.

```csharp
public sealed record TransferFunds(Guid FromAccountId, Guid ToAccountId, decimal Amount) : ICommand;

public sealed class SecondApproverGuard : ICommandGuard<TransferFunds>
{
    public Task<Verdict> DecideAsync(TransferFunds command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return Task.FromResult(command.Amount > 1000m
            ? Verdict.Deny("transfers above the threshold need a second approver", code: "SECOND_APPROVER")
            : Verdict.Allow);
    }
}

public sealed class TransferFundsHandler : ICommandHandler<TransferFunds>
{
    private readonly IAccountLedger _ledger;

    public TransferFundsHandler(IAccountLedger ledger)
    {
        _ledger = ledger;
    }

    public Task HandleAsync(TransferFunds command, CancellationToken cancellationToken = default)
    {
        return _ledger.TransferAsync(command.FromAccountId, command.ToAccountId, command.Amount, cancellationToken);
    }
}

public interface IAccountLedger
{
    Task TransferAsync(Guid fromAccountId, Guid toAccountId, decimal amount, CancellationToken cancellationToken);
}
```

Guards run in the first stage, global guards before message-specific guards, ascending by `[HandlerPriority]` inside each group. The stage stops at the first refusal, because one reason is enough for a caller who may not proceed and listing the rest would tell an unauthorized caller more than they should learn. A denial reports `MediationOutcome.Denied`, reaches completion handlers with its reason and code, and reaches the caller as `LiteBusMessageDeniedException` naming the guard, unless a refusal mapper applies. Error handlers never see a denial, because an error handler exists to recover from faults and must not be able to undo a refusal.

## Validators Return a Validity

The validator contracts are `ICommandValidator<TCommand>`, `IQueryValidator<TQuery>`, and `IEventValidator<TEvent>`, each deriving from `IMessageValidator<TMessage>`. `ValidateAsync` returns `Task<Validity>`. `Validity.Valid` is the default value. `Validity.Invalid(message, member, code)` reports one failure, and `Validity.Invalid(failures)` reports a sequence of `ValidationFailure` values; an empty sequence returns `Validity.Valid`. Each failure carries a message, an optional member name, and an optional code.

```csharp
public sealed record RefundOrder(Guid OrderId, decimal Amount, string Reason) : ICommand<Guid>;

public sealed class RefundOrderValidator : ICommandValidator<RefundOrder>
{
    public Task<Validity> ValidateAsync(RefundOrder command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var failures = new List<ValidationFailure>();

        if (command.Amount <= 0m)
        {
            failures.Add(new ValidationFailure("the amount must be positive", nameof(command.Amount), "AMOUNT_NOT_POSITIVE"));
        }

        if (string.IsNullOrWhiteSpace(command.Reason))
        {
            failures.Add(new ValidationFailure("the reason must be supplied", nameof(command.Reason)));
        }

        return Task.FromResult(Validity.Invalid(failures));
    }
}
```

Validators are the one decision stage that does not stop at the first answer. Every validator runs, global validators first and then message-specific ones, and the stage merges all failures into one invalid decision. A caller fixing a malformed refund should see the amount and the reason in one answer instead of one problem per round trip. The mediation reports `MediationOutcome.Invalid`, the caller receives `LiteBusMessageInvalidException` with every failure on its `Failures` property, and error handlers do not run. [Validation and Inbound Parsing](validation.md) covers validator composition, parsers, and failure shapes in full.

## Shortcuts Answer or Deny

A shortcut runs after guards and validators, so it sees only well-formed messages the caller is allowed to send. It answers when the work already happened or the result is already known, and the main handler never runs. The contracts follow the result rule: a contract that names a result exists where the axis has one.

| Contract | Message |
| --- | --- |
| `ICommandShortcut<TCommand>` | Command with no result |
| `ICommandShortcut<TCommand, TCommandResult>` | Command with a result |
| `IQueryShortcut<TQuery, TQueryResult>` | Query |
| `IStreamQueryShortcut<TQuery, TQueryResult>` | Stream query |
| `IEventShortcut<TEvent>` | Event |

For a message with no result, the shortcut returns `Shortcut`. `Shortcut.None` is the default and proceeds to the main handler. `Shortcut.Answer(reason, code)` skips the handler and reports `Answered`, which audit trails record as a success because nothing was refused.

```csharp
public sealed record ProcessPaymentCommand(Guid PaymentId, decimal Amount) : ICommand;

public sealed class SkipAppliedPayment : ICommandShortcut<ProcessPaymentCommand>
{
    private readonly IPaymentLedger _ledger;

    public SkipAppliedPayment(IPaymentLedger ledger)
    {
        _ledger = ledger;
    }

    public async Task<Shortcut> TryAnswerAsync(ProcessPaymentCommand command, CancellationToken cancellationToken = default)
    {
        if (await _ledger.AlreadyProcessedAsync(command.PaymentId, cancellationToken).ConfigureAwait(false))
        {
            return Shortcut.Answer("the payment was already applied", code: "PAYMENT_ALREADY_APPLIED");
        }

        return Shortcut.None;
    }
}
```

For a message that produces a result, the shortcut returns `Shortcut<TMessageResult>`, so the compiler checks the supplied value. `Shortcut<T>.Answer(result, reason, code)` hands the caller `result` and reports `Answered` with no handler run; for a stream query the result type is `IAsyncEnumerable<T>` and answering with an empty sequence hands the caller a stream with no items. A shortcut may also deny through `Shortcut.Deny(reason, code)` or `Shortcut<T>.Deny(reason, code)`, reserved for a refusal that can only be decided at the shortcut stage, such as an idempotency claim another delivery still holds. A shortcut denial ends the mediation exactly as a guard denial does, with `Denied` reported, error handlers skipped, and a refusal mapper applied. Anything a guard could decide belongs to a guard, which runs first.

Analyzer rule `LB1019` warns when a shortcut implements the untyped contract for a message that produces a result. The untyped answer cannot carry a result, so answering fails at runtime with `LiteBusConfigurationException` naming the typed contract to use. The trap compiles because `ICommand<TResult>` derives from `ICommand`, which is why the rule reports the declaration at build time. Implement `ICommandShortcut<TCommand, TCommandResult>` (or the query equivalent) instead. A denial carries no result either way, but direct registration of the untyped contract on a result message is still rejected.

## Decisions Stop the Pipeline

Every returned decision value has one meaning, and the pipeline acts on it without a later stage running by accident:

| Returned value | Meaning | Outcome |
| --- | --- | --- |
| `Verdict.Allow` | The message may proceed | Continues |
| `Verdict.Deny(reason, code)` | The message is refused | `Denied` |
| `Validity.Valid` | The message is well-formed | Continues |
| `Validity.Invalid(...)` | The message is malformed | `Invalid` |
| `Shortcut.None` | No answer; proceed | Continues |
| `Shortcut.Answer(reason)` | The work was already applied | `Answered` |
| `Shortcut<T>.Answer(result, reason)` | The result was already known | `Answered` |
| `Shortcut.Deny(reason, code)` | Refused at the shortcut stage | `Denied` |
| `Shortcut<T>.Deny(reason, code)` | Refused at the shortcut stage | `Denied` |

When any deciding stage stops the pipeline, later decision stages, pre-handlers, context loaders, the main handler, and post-handlers do not run. Error handlers do not run either. Completion handlers still run and observe the outcome with its reason, so an answered, denied, or invalid mediation leaves an explanation in the completion context and in any audit record. Suppression after the handler ran is different: a handler that calls `SuppressPostHandlers()` reports `Succeeded`, because the main handler did run. See [The Handler Pipeline](pipeline.md) for the stage order and suppression.

## Read Decisions as Values With Try Methods

The ordinary mediator methods convert a denial and a validation failure to exceptions. `SendAsync` raises `LiteBusMessageDeniedException` or `LiteBusMessageInvalidException`, and an HTTP endpoint catches them to produce a 403 or a validation problem response. The `Try` methods return the same ending as a `MediationResult` value: `TrySendAsync` on `ICommandMediator`, `TryQueryAsync` on `IQueryMediator`, and `TryMediateAsync` on `IMessageMediator` (see [Direct Message Mediation](direct-mediation.md)).

| Member | Meaning |
| --- | --- |
| `Outcome` | How the mediation ended |
| `Reason` | Why the pipeline stopped, or `null` |
| `Code` | Machine-readable code, or `null`; switch on this |
| `Failures` | Every validator failure, empty for other outcomes |
| `IsSuccess` | `true` for `Succeeded` and `Answered` |
| `Value`, `HasValue` | The produced value, and whether one exists |

```csharp
public static async Task<IResult> RefundAsync(
    ICommandMediator commands,
    RefundOrder command,
    CancellationToken cancellationToken)
{
    var result = await commands.TrySendAsync(command, cancellationToken: cancellationToken).ConfigureAwait(false);

    if (result.IsDenied)
    {
        return Results.Forbid();
    }

    if (result.IsInvalid)
    {
        return Results.ValidationProblem(result.Failures
            .GroupBy(failure => failure.Member ?? string.Empty)
            .ToDictionary(group => group.Key, group => group.Select(failure => failure.Message).ToArray()));
    }

    return Results.Ok(result.Value);
}
```

On `MediationResult<T>`, read `IsSuccess` before `Value` and test `HasValue` before reading `Value` on a refusal path: a refusal produces no value unless a refusal mapper supplied one, in which case the mapped value arrives alongside the `Denied` or `Invalid` outcome. A refusal that escapes from deeper in the call is reported the same way. When a handler sends a command its guard denies and lets the denial exception escape, or throws a denial or invalid exception itself, the `Try` result is `Denied` or `Invalid` with the reason, code, and failures the exception carries. A genuine fault still throws from every `Try` method, including `MessageFaultException`, `NoHandlerFoundException`, and `MultipleHandlerFoundException`.

`MediationResult<T>.Map` projects a produced value into another result type while preserving refusal endings. It applies the projection to `Succeeded` and `Answered` values and forwards `Denied` and `Invalid` results unchanged, without a value. A refusal that carried a refusal-mapped value is forwarded with no projected value, because `Map` transforms successful results only. With the `LookupCurrencyRate` message from [Direct Message Mediation](direct-mediation.md), the projection turns a rate into display text and leaves a refusal as a refusal:

```csharp
var rateResult = await mediator.TryMediateAsync(new LookupCurrencyRate(currency), cancellationToken: cancellationToken).ConfigureAwait(false);
var quote = rateResult.Map(rate => $"{currency}: {rate:0.00}");
```

## Evaluate Before You Send

`EvaluateAsync` on `ICommandMediator`, `IQueryMediator`, and `IMessageMediator` returns a `MediationDecision` describing what the guard and validator stages would say, without performing the message. `IsAllowed` reports `Succeeded`, `IsDenied` reports a guard refusal, and `IsInvalid` reports validator failures, with `Reason`, `Code`, and `Failures` carried on the decision. No other outcome is possible, because nothing was performed.

```csharp
public sealed record ApproveRefundCommand(Guid ApproverId, Guid RequesterId) : ICommand;

public static async Task<bool> CanApproveRefundAsync(
    ICommandMediator commands,
    Guid approverId,
    Guid requesterId,
    CancellationToken cancellationToken)
{
    var decision = await commands.EvaluateAsync(
        new ApproveRefundCommand(approverId, requesterId),
        cancellationToken: cancellationToken).ConfigureAwait(false);

    return decision.IsAllowed;
}
```

Evaluation runs guards and validators only. It never runs shortcuts, pre-handlers, or context loaders, and it runs no main handler, post-handler, completion handler, or audit capture. Shortcuts act rather than decide: the shipped idempotency shortcut claims a key, and a cache shortcut warms an entry. Evaluating a page of controls must not claim keys for commands nobody submitted or warm entries for reads nobody made. Pre-handlers prepare work that will happen, and context loaders load state after pre-handlers inside the unit of work, so both belong to a mediation that sends. A message evaluation reports as permitted may still be answered from a cache when it is actually sent.

Evaluation puts one obligation on guards: a guard must stay free of effects a caller would not want from a permission question. Loading an aggregate inside a guard to reach a verdict is acceptable, and the load repeats on every evaluation. When the load is expensive, check the execution context data store before loading a second copy. See [Execution Context and Identity](execution-context.md) for the data store guards share with handlers.

## Refusal Mappers Turn a Refusal Into Your Result Type

Without a mapper, a refusal on a result-producing message reaches the caller as an exception, because the method owes a value it cannot produce. When your application models failure in its own result type, register an `IMessageRefusalMapper<TMessage, TMessageResult>` and the refusal arrives as that value instead. The axis contracts are `ICommandRefusalMapper<TCommand, TCommandResult>`, `IQueryRefusalMapper<TQuery, TQueryResult>`, and `IStreamQueryRefusalMapper<TQuery, TQueryResult>`, typed over `IAsyncEnumerable<TQueryResult>` because the value a stream query produces is the stream itself. Returning an empty sequence hands the caller a refusal it enumerates as no items. Events have no mapper: an event produces no result, so there is no value a mapper could return, and a refused event always raises.

```csharp
public sealed record PaymentResult(bool Succeeded, string? Code, string? Reason);

public sealed class PaymentResultRefusalMapper : ICommandRefusalMapper<ICommand, PaymentResult>
{
    public PaymentResult Map(ICommand command, Refusal refusal)
    {
        var outcome = refusal.IsDenied ? "denied" : "invalid";
        return new PaymentResult(false, refusal.Code, $"{outcome}: {refusal.Reason}");
    }
}
```

A `Refusal` carries `Outcome` (`Denied` or `Invalid`, the only two refusals that exist), `Reason`, `Code`, and `IsDenied`. Switch on `Code` rather than parsing `Reason`, which is prose written for a person. One registration against `ICommand` returning `PaymentResult` covers every command that produces a `PaymentResult`; a mapper registered against a concrete message wins over one registered against a base type, and two mappers at the same level fail composition. The mapping is synchronous and stays pure: it runs on the refusal path, where calling a database is what the decision avoided. Register the mapper with the same handler registrations as guards and handlers, by assembly scan or by type.

A mapper and a `Try` method answer different callers. A mapper is for an application whose own result type models failure on every call, so every refusal expresses in that type. `MediationResult` is for a caller that wants the framework classification and needs no type of its own. Where a mapper is registered, both views exist at once: the ordinary method returns the mapped value, and the `Try` result carries that value with the `Denied` or `Invalid` outcome beside it.

## Turn a Thrown Exception Into a Refusal With RefusalMapping

Some failures escape a handler as domain exceptions rather than pipeline decisions, such as an order limit check deep in a handler. `[RefusalMapping]` declares the transport-neutral refusal one exception type maps to, so throwing the exception ends the mediation as that refusal:

```csharp
[RefusalMapping("shop.order-limit", nameof(RefusalKind.Invalid), "Order limit exceeded")]
public sealed class OrderLimitExceededException : Exception;
```

The attribute takes an exact refusal code or a prefix pattern ending in `.*`, a `RefusalKind` name (`Denied`, `Invalid`, `Conflict`, `NotFound`, or `Unavailable`; prefer `nameof(RefusalKind.Invalid)` over a literal), a stable short title, and an optional retryable flag that defaults to `false`. One attribute declares one refusal for one exception type, and registration fails composition on an unknown kind name or on a non-exception type.

You register attributed types by assembly scan on the messaging builder:

```csharp
public static void ConfigureRefusals(ILiteBusBuilder liteBus)
{
    liteBus.AddMessaging(messaging => messaging.Refusals.AddFromAssembly(
        typeof(OrderLimitExceededException).Assembly,
        "orders"));
}
```

Composition records each mapping and registers a translator for the collected translations, consulted after any translator you register explicitly. An `Invalid` kind ends the mediation as `Invalid`; every other kind ends it as `Denied`. When several declared mappings match one thrown exception, the mapping declared nearest the thrown type wins. From there the refusal behaves like any other: `Try` methods report it as a value, ordinary methods raise the refusal exception, refusal mappers see it, and completion handlers observe the refusal outcome.

## Classify Faults as Refusals

A fault raised after the decision stages never passed a guard. A duplicate key at commit time, or a concurrency fault from the main handler, reaches the caller as a storage exception that every application maps by hand at its boundary. An `IFaultRefusalClassifier` moves that mapping into the pipeline: `TryClassify(exception, out refusal)` returns `true` when the fault is a refusal the caller should act on, and the mediation ends as that refusal instead.

```csharp
public sealed class DuplicatePaymentClassifier : IFaultRefusalClassifier
{
    public bool TryClassify(Exception exception, out Refusal refusal)
    {
        if (exception is DuplicatePaymentException duplicate)
        {
            refusal = Refusal.Denied($"'{duplicate.Reference}' is already taken", "PAYMENT_REFERENCE_TAKEN");
            return true;
        }

        refusal = default;
        return false;
    }
}
```

Classifiers are singletons and stay stateless: a pure predicate over the exception, with no I/O, no mutation, and no throwing. The pipeline consults them in registration order and the first match wins, so register the most specific classifier first. Register a type with `messaging.UseFaultRefusalClassifier<TClassifier>()`, or a configured instance with `messaging.UseFaultRefusalClassifierInstance(classifier)`. A fault from any stage is offered, including the completion stage, where a commit fault becomes a refusal the caller branches on. A classified fault skips error handlers, refusal mappers see it like any other refusal, and the fault stays available as the inner exception of the refusal exception the caller catches.

LiteBus ships classifiers for the faults your storage raises at commit time:

| Classifier | Package | Recognizes |
| --- | --- | --- |
| `PostgreSqlConstraintRefusalClassifier` | `LiteBus.Storage.PostgreSql` | Unique (`23505`) and exclusion (`23P01`) violations on mapped constraints |
| `MartenConcurrencyRefusalClassifier` | `LiteBus.Commands.Storage.Marten` | Marten concurrency and event-stream version conflicts |
| `EfCoreConcurrencyRefusalClassifier` | `LiteBus.Storage.EntityFrameworkCore` | EF Core concurrency conflicts |
| `SqliteConstraintRefusalClassifier` | `LiteBus.Storage.Sqlite` | SQLite unique and primary-key violations |

The PostgreSQL classifier takes an instance, because it carries your constraint map (constraint names compare with ordinal case sensitivity):

```csharp
liteBus.AddMessaging(messaging =>
{
    messaging.UseFaultRefusalClassifier<MartenConcurrencyRefusalClassifier>();
    messaging.UseFaultRefusalClassifierInstance(new PostgreSqlConstraintRefusalClassifier(
        new Dictionary<string, string> { ["ux_orders_reference"] = "ORDER_REFERENCE_TAKEN" }));
});
```

Both shipped classifiers walk the whole exception graph: the `InnerException` chain and every exception in an `AggregateException`, because a batched commit reports several failures at once and its `InnerException` is only the first. The Marten classifier reports the `concurrency.conflict` code through its `ConcurrencyConflictCode` constant, and other faults pass through untouched. Cancellation is never offered to a classifier, an exception that already carries a refusal is never reclassified, and a `MessageFaultException` is never classified. With no classifier registered, every fault behaves as it did before classifiers existed: it faults the mediation and reaches error handlers.

One completion-stage rule matters. A classified fault raised by a completion handler, such as the unit-of-work commit, supersedes the ending the mediation had reached: remaining completion handlers do not run, refusal mappers do not apply because the main handler already produced the caller's value, and the caller receives the refusal exception. With no classifier for that fault, the completion fault propagates as a fault instead.

## Refusal, Exception, and Fault

The pipeline ends a mediation in one of three ways, and the caller-facing shape stays consistent across mediators:

| Ending | Produced by | Caller sees | Outcome |
| --- | --- | --- | --- |
| Refusal | Guard deny, shortcut deny, classifier, `RefusalMapping` | `Try` value or denial exception | `Denied` |
| Invalid | Validators, `RefusalMapping` with `Invalid` kind | `Try` value or invalid exception | `Invalid` |
| Answered | Shortcut answer | The supplied value, no exception | `Answered` |
| Fault | A stage throws an unrecognized exception | The original exception, unless an error handler recovers | `Failed` |
| Configuration fault | Missing port, unknown setting, unreachable dependency | `MessageFaultException`, logged | `Failed` |

LiteBus never reports a configuration fault as a refusal. A missing permission lookup, an unknown sign-in instant, a missing mapping, or an unreachable store ends the mediation as `Failed` with a `MessageFaultException` carrying a stable fault code, and transports answer it as a server error. Refusal mappers rewrite refusals only, classifiers never see a `MessageFaultException`, and no `Try` method converts it to a value. The fault is what an operator fixes; the refusal is what a caller acts on. Keeping the two apart is what lets an HTTP endpoint return 403 for a denial, a validation problem for `Invalid`, and 500 for a fault, with no exception-type guessing at the boundary.

Error handlers sit on the fault side of the line. They recover faults by marking the error handled, and they never see a refusal, an invalid message, or a cancellation. A recovered fault still reports `Failed` to completion handlers, with no exception carried, because a fault occurred even though nothing propagated to the caller.

## Next

- [The Handler Pipeline](pipeline.md) -- stage order, context loaders, priority bands, and plan inspection.
- [Validation and Inbound Parsing](validation.md) -- validator composition and failure shapes.
- [Direct Message Mediation](direct-mediation.md) -- `TryMediateAsync` and `EvaluateAsync` without an axis marker.
- [Roslyn Analyzers](../reference/analyzers.md) -- `LB1019`, `LB1033`, and `LB1034` at build time.
