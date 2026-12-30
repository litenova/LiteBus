# Direct Message Mediation

Direct mediation sends a plain message through `IMessageMediator` and runs the full LiteBus pipeline for that message. You use it for internal messages that read state, stream rows, or delegate one command inside one boundary, where `ICommand`, `IQuery`, or `IEvent` would state the wrong contract.

Prerequisites: [Core Mediation](README.md) and [The Handler Pipeline](pipeline.md).

## Why and When to Use

The axis mediators require each message to claim a semantic role. A command changes state and commits once, a query reads and produces one result, and an event broadcasts one fact to many handlers. Internal work often fits none of those roles. A pricing job that looks up a currency rate, an entitlement check that reads cached grants, or a boundary message that forwards one command for a tenant has no durable meaning outside the process that sends it. Marking such a message as `ICommand` invites inbox storage and idempotency rules it does not need, and marking it as `IQuery` claims a read contract the code does not keep.

Direct mediation keeps the same nine-stage pipeline (guards, validators, shortcuts, pre-handlers, context loaders, main handler, post-handlers, error handlers, completion handlers) and the same registration model, without an axis marker. Use `IMessageMediator` when the message is local to your composition, resolves to exactly one handler, and belongs to no durable contract. Do not use direct mediation for a message you persist to the inbox or outbox, for a fact that several handlers must react to, or for work another application must send. Those cases belong on `ICommandMediator`, `IQueryMediator`, or `IEventMediator`, where the axis contract states the semantics and carries settings types for that axis.

| Question | Direct mediation | Axis mediator |
| --- | --- | --- |
| Message contract | `IProducesResult<T>` or no result | `ICommand`, `IQuery`, or `IEvent` |
| Main handlers | Exactly one, or mediation throws | One for command and query, many for events |
| Durable storage | Not applicable | Contract registration required |
| Entry methods | `MediateAsync`, `TryMediateAsync` | `SendAsync`, `QueryAsync`, `PublishAsync` |

## Send a Message With MediateAsync

A result-producing direct message implements `IProducesResult<TMessageResult>`. Its handler implements `IAsyncMessageHandler<TMessage, TMessageResult>`, and a message with no result uses `IAsyncMessageHandler<TMessage>`. `IReadOnlyMessage` is an additional marker for a message whose handling only reads state; `IQuery` derives from it, and a direct message implements it to declare read-only semantics without adopting the query axis.

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Mediation/OrderMediationSnippets.cs#direct-mediation-example -->
```csharp
public sealed record LookupCurrencyRate(string CurrencyCode) : IReadOnlyMessage, IProducesResult<decimal>;

public sealed record StreamExchangeRates(string BaseCurrency) : IReadOnlyMessage, IStreamMessage<decimal>;

public sealed class LookupCurrencyRateHandler : IAsyncMessageHandler<LookupCurrencyRate, decimal>
{
    public Task<decimal> HandleAsync(LookupCurrencyRate message, CancellationToken cancellationToken = default)
        => Task.FromResult(message.CurrencyCode == "EUR" ? 1.00m : 1.08m);
}

public static class DirectMediationUsage
{
    public static async Task<MediationResult<string>> QuoteAsync(
        IMessageMediator mediator,
        string currency,
        CancellationToken cancellationToken)
    {
        var result = await mediator.TryMediateAsync(new LookupCurrencyRate(currency), cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Map(rate => $"{currency}: {rate:0.00}");
    }
}
```

You register direct messages and their handlers on the messaging builder, by type or by assembly scan:

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| Register the message type and handler | Required | `NoHandlerFoundException` at mediation |
| Implement `IProducesResult<T>` for a result | Required for a typed return | The result is computed and discarded |
| Implement `IReadOnlyMessage` for a read | Optional | Analyzers treat the handler as side-effecting |
| Register a second handler for one message | Do not | `MultipleHandlerFoundException` at mediation |

```csharp
builder.Services.AddLiteBus(liteBus =>
{
    liteBus.AddMessaging(messaging => messaging
        .RegisterFromAssembly(typeof(LookupCurrencyRate).Assembly));
});
```

`MediateAsync` has two core shapes. The `object` overload mediates any message and completes with a `Task`; if the message implements one `IProducesResult<T>` contract, its result-producing pipeline runs and the result is discarded. The generic overload takes `IProducesResult<TMessageResult>` and returns `Task<TMessageResult>` with the handler result or the value an answering shortcut supplied. Extension methods add a single routing tag: `MediateAsync(message, tag, cancellationToken)` and `StreamAsync(message, tag, cancellationToken)`.

| Call | Message argument | Returns |
| --- | --- | --- |
| `MediateAsync` | `object` | `Task` |
| `MediateAsync<T>` | `IProducesResult<T>` | `Task<T>` |
| `TryMediateAsync` | `object` | `Task<MediationResult>` |
| `TryMediateAsync<T>` | `IProducesResult<T>` | `Task<MediationResult<T>>` |
| `StreamAsync<T>` | `IStreamMessage<T>` | `IAsyncEnumerable<T>` |
| `EvaluateAsync` | `object` | `Task<MediationDecision>` |

## Stream Results With IStreamMessage

`IStreamMessage<TMessageResult>` states the element type a streaming message produces and derives from `IProducesResult<TMessageResult>`, so registry rules that read a declared result type recognize streaming messages in the same way as result messages. `IStreamQuery<TQueryResult>` derives from `IStreamMessage<TQueryResult>`; a direct streaming message implements `IStreamMessage<T>` and its handler yields elements through one stream handler.

`StreamAsync` returns a single-enumeration `IAsyncEnumerable<T>`. The dispatch scope is created lazily on first resolution and disposed when enumeration ends or the enumerator is disposed, and a second `GetAsyncEnumerator` call throws `InvalidOperationException`. Enumerate the sequence once, inside the scope where your handlers live, and pass the cancellation token that bounds the enumeration.

## Settings Per Call

`MessageMediationSettings` carries the per-call values for direct mediation, so you do not construct a low-level `MessageMediationRequest<TMessage, TMessageResult>`. You pass settings as the optional second argument on `IMessageMediator`, or you call the extension overloads that supply default settings or one routing tag.

| Setting | Default | Effect |
| --- | --- | --- |
| `Routing` | New `MessageRoutingSettings` | Tags and handler predicate for this call |
| `Items` | Empty dictionary | String-keyed state shared across stages |
| `Identity` | `null` | Principal and tenant this mediation runs for |
| `Cause` | `null` | Committed fact that caused a root mediation |

`MessageRoutingSettings` decides which handlers participate. When `Tags` is empty, every registered handler is considered; otherwise only handlers with at least one matching tag run. `HandlerPredicate` runs after tag filtering and accepts every handler by default. Set a tag on the handler at registration, filter with it here, and the same message can resolve to different handlers in different calls.

When `Identity` is `null`, the mediator inherits an enclosing mediation identity or reads one from the registered `IExecutionIdentityProvider`. Set it when the caller is known only at the call site, such as a background job running for one tenant. `MessageMediationSettings.ForTenant(tenantId)` builds settings with the identity set from the tenant id, and a blank tenant yields `ExecutionIdentity.Anonymous`. `Cause` stays `null` for application-started and nested mediation; dispatchers set it from envelope fields for a root mediation, and the mediator copies it into the execution context.

```csharp
public static async Task<string> QuoteForTenantAsync(
    IMessageMediator mediator,
    string tenantId,
    string currency,
    CancellationToken cancellationToken)
{
    var settings = MessageMediationSettings.ForTenant(tenantId);
    settings.Items["Source"] = "pricing-job";

    var rate = await mediator.MediateAsync(new LookupCurrencyRate(currency), settings, cancellationToken);
    return $"{tenantId}: {currency}: {rate:0.00}";
}
```

## Return the Outcome as a Value

`MediateAsync` throws `LiteBusMessageDeniedException` or `LiteBusMessageInvalidException` when a guard, validator, or shortcut stops the pipeline and no refusal mapper applies. `TryMediateAsync` returns the same ending as a `MediationResult` value. Read `Outcome`, `Reason`, `Code`, and `Failures` to branch, and test `IsSuccess`, `IsDenied`, or `IsInvalid` before you read `Value`. On `MediationResult<T>`, test `HasValue` before `Value`: a refusal with no mapper produces no value, and `HasValue` separates a produced `null` from no value at all.

| Member | Meaning on refusal |
| --- | --- |
| `Outcome` | `Denied` or `Invalid` |
| `Reason` | Prose reason written for a person |
| `Code` | Machine-readable code, or `null` |
| `Failures` | Every validator failure, empty otherwise |
| `Value`, `HasValue` | Absent unless a refusal mapper supplied one |

A genuine fault still throws from `TryMediateAsync`: `NoHandlerFoundException`, `MultipleHandlerFoundException`, and `MessageFaultException` for a missing port or unreachable dependency. A decision is a value and a fault is an exception, on the direct mediator exactly as on the axis mediators.

`MediationResult<T>.Map` projects a produced value into another result type. It applies the projection to `Succeeded` and `Answered` results and forwards `Denied` and `Invalid` results unchanged, without a value. A refusal that carried a refusal-mapped value is forwarded as a refusal with no projected value, because `Map` transforms successful results only. `Map` throws `ArgumentNullException` for a `null` projection and `InvalidOperationException` for an uninitialized result with no value on a success outcome. The `QuoteAsync` method in the snippet above maps a `decimal` rate to a display string while preserving a refusal as a refusal.

## Evaluate Without Sending

`EvaluateAsync` runs the guard and validator stages for a message and returns a `MediationDecision` with `IsAllowed`, `IsDenied`, or `IsInvalid`. It runs no shortcuts, pre-handlers, context loaders, main handler, post-handlers, or completion handlers, so it claims no idempotency key and acquires no hold. Use it when a caller asks whether an action is permitted before you render a control or confirm input. [Decisions and Refusals](decisions-and-refusals.md) covers the decision members and the reasons evaluation skips the acting stages.

## Analyzer Rules for Direct Messages

Three analyzer rules read the direct-message contracts. Each rule states a constraint the pipeline itself cannot state, because the constraint concerns dependencies and call structure rather than one mediation.

| Rule | Reports | Direct mediation effect |
| --- | --- | --- |
| `LB1003` | Side-effecting dependency in a read handler | Handlers of `IReadOnlyMessage` stay read-only |
| `LB1023` | Nested mediation in a command handler | Reads and evaluation inside a handler stay permitted |
| `LB1036` | More than one command dispatched in one handler | One delegated command per boundary handler |

`LB1003` warns when a handler for a read-only message depends on a side-effecting API: `ICommandMediator`, `IEventMediator`, an inbox or outbox writer, or a transport publisher. A direct handler for `LookupCurrencyRate` that injects `ICommandMediator` draws the warning. Read state through `IQueryMediator`, through `IMessageMediator` with another `IReadOnlyMessage`, or through a read store with no writer surface.

`LB1023` warns when a command handler mediates another message inside its handle method, and it reports nothing until you set `litebus_forbid_nested_commands = true` in `.editorconfig`. The runtime counterpart is `CommandModuleBuilder.ForbidNestedCommands()`, which throws `NestedMediationException` before the inner pipeline starts. Queries through `IQueryMediator` are not reported, because a read nests no unit of work. By the same rule, mediating an `IReadOnlyMessage` through `IMessageMediator` and calling `EvaluateAsync` for a guard check are not reported.

`LB1036` warns when a non-command message handler dispatches more than one independent command along one execution path, and it pairs with `litebus_forbid_multiple_commands_per_scope = true` and `CommandModuleBuilder.ForbidMultipleCommandsPerScope()`. Each dispatched command commits on its own, so a handler that sends two commands can leave the first commit in place when the second fails. A boundary message that delegates to exactly one command is the pattern the rule leaves room for. Dispatch several commands atomically through `ICommandBatchMediator`, or coordinate separate commits through the transactional outbox or a saga.

## Next

- [The Handler Pipeline](pipeline.md) -- the nine stages that run for every direct message.
- [Decisions and Refusals](decisions-and-refusals.md) -- guards, shortcuts, `Try` outcomes, and refusal mappers.
- [Commands](commands.md) -- the axis mediator to use when the message must claim command semantics.
