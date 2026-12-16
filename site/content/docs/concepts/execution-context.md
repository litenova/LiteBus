# Execution Context

The execution context is the shared state for a single mediation call. Pre-handlers, the main handler, and post-handlers use it to pass data to each other and to read the cancellation token and tags. They can also abort the pipeline and override the result, all without changing the message contract. This page is for a developer coordinating handlers within one `SendAsync`, `QueryAsync`, or `PublishAsync` call.

Read [The Handler Pipeline](handler-pipeline.md) first. The context is what the stages described there share.

## Execution Context Contents and Lifetime

The context holds metadata about the current mediation. It carries a cancellation token, a string-keyed `Items` bag, a type-keyed `Data` store, the mediation tags, the handled instant, who the mediation runs for, and the result slot. It is created when a message enters a mediator and lives until that mediation completes.

LiteBus stores it in an `AsyncLocal<IExecutionContext>`, so it stays ambient and flows across `async`/`await` boundaries within one logical call.

### Accessing the Current Context

Take `IExecutionContext` as a constructor dependency. It is registered as a scoped service, so resolving it returns the context of the current mediation. The dependency appears in the handler's type signature, where a reader and a unit test can both see it:

```csharp
public sealed class CancelOccurrenceCommandHandler : ICommandHandler<CancelOccurrenceCommand>
{
    private readonly IExecutionContext _context;

    public CancelOccurrenceCommandHandler(IExecutionContext context) => _context = context;

    public Task HandleAsync(CancelOccurrenceCommand command, CancellationToken cancellationToken = default)
    {
        var occurrence = _context.Data.Get<Occurrence>();
        return Task.CompletedTask;
    }
}
```

Scoped means per mediation here, not per request. The mediator creates one dispatch scope per mediation from the root scope factory, so the dispatch scope is a sibling of the ambient HTTP request scope rather than a child of it. A scoped `DbContext` in a handler is not the request's, and two `SendAsync` calls in one request get two different scoped instances. State that belongs to the message belongs in `Data`, not in a scoped service.

Resolving `IExecutionContext` outside a mediation throws `NoExecutionContextException`, and a singleton must not take it.

For code that runs outside dependency injection, `AmbientExecutionContext.Current` reaches the same context statically.

```csharp
using LiteBus.Messaging.Abstractions;

public class MyHandler : ICommandHandler<MyCommand>
{
    public Task HandleAsync(MyCommand command, CancellationToken cancellationToken = default)
    {
        // Access the current context
        IExecutionContext context = AmbientExecutionContext.Current;

        // Use context properties
        if (context.Tags.Contains("Admin"))
        {
            // ...
        }

        return Task.CompletedTask;
    }
}
```

## Typed Data, Items, Identity, Cause, and Result

### Typed Data

`Data` is an `IHandleContextData`, a store keyed by the CLR type of the value rather than by a string. Use it whenever one stage resolves something a later stage needs.

`Data` exists for a guard whose decision depends on loaded state. Authorization that must read an aggregate cannot move out of the handler unless the handler can reuse what the guard loaded. Without `Data`, putting the check in a guard would load the same aggregate twice for every message.

```csharp
public sealed class CancelOccurrenceGuard : ICommandGuard<CancelOccurrenceCommand>
{
    private readonly IOccurrenceRepository _occurrences;
    private readonly IAuthorizer _authorizer;

    public CancelOccurrenceGuard(IOccurrenceRepository occurrences, IAuthorizer authorizer)
    {
        _occurrences = occurrences;
        _authorizer = authorizer;
    }

    public async Task<Verdict> DecideAsync(
        CancelOccurrenceCommand message,
        CancellationToken cancellationToken = default)
    {
        var occurrence = await _occurrences.LoadAsync(message.OccurrenceId, cancellationToken);

        if (occurrence is null)
        {
            return Verdict.Deny("the occurrence does not exist");
        }

        if (!await _authorizer.MayCancelAsync(occurrence, cancellationToken))
        {
            return Verdict.Deny("not permitted to cancel this occurrence");
        }

        AmbientExecutionContext.Current.Data.Set(occurrence);
        return Verdict.Allow;
    }
}

public sealed class CancelOccurrenceCommandHandler : ICommandHandler<CancelOccurrenceCommand>
{
    public Task HandleAsync(CancelOccurrenceCommand message, CancellationToken cancellationToken = default)
    {
        // The guard already loaded it. No second round trip, and no cast.
        var occurrence = AmbientExecutionContext.Current.Data.Get<Occurrence>();
        occurrence.Cancel();
        return Task.CompletedTask;
    }
}
```

`Data` offers five unkeyed operations and the same five keyed by an object:

| Member | Behavior |
| --- | --- |
| `Set<T>(value)` | Stores the value under `T`, replacing any value already there. |
| `Get<T>()` | Returns the value, or throws `HandleContextDataNotFoundException` naming `T`. |
| `TryGet<T>(out value)` | Returns `false` instead of throwing when the value is absent. |
| `Contains<T>()`, `Remove<T>()` | Presence check and removal. |
| `Get<T>(key)` | Returns the value stored under `T` and `key`, or throws `HandleContextDataNotFoundException` naming `T` and the key. |
| `TryGet<T>(key, out value)` | Returns `false` instead of throwing when no value is present for that type and key. |
| `Set<T>(key, value)` | Stores the value under `T` and `key`, replacing any value already there. |
| `Contains<T>(key)` | Presence check for that type and key. |
| `Remove<T>(key)` | Removal for that type and key. |

Keyed members throw `ArgumentNullException` when the key is `null`.

Use `Get<T>` where an earlier stage must have supplied the value, so a missing value fails as the wiring error it is. Use `TryGet<T>` where the value is genuinely optional. A guard that can deny is the first case. If the guard allowed the message, the value is there.

The unkeyed slot holds one value per type, so wrap a primitive in a named type instead of storing a bare `string` that two unrelated stages could both write. Store under a base type or interface by naming the type parameter explicitly: `Data.Set<IOccurrence>(occurrence)`.

Where one mediation legitimately holds several values of one type, pass a key. A command naming two accounts stores each under its own identifier and the handler reads each back by the identifier it already has:

```csharp
// Guard
context.Data.Set(command.DebitAccountId, debit);
context.Data.Set(command.CreditAccountId, credit);

// Handler
var debit = context.Data.Get<Account>(command.DebitAccountId);
```

Keys are compared with `object.Equals`, so an identifier value object works as a key directly. A keyed entry and the unkeyed entry of the same type are separate slots. A stage that stores unkeyed cannot erase a keyed entry by accident, and a keyed read against an unkeyed value reports the key it could not find.

Access is synchronised, so event handlers running in parallel over one context can read and write safely. Two handlers that race to set the same type still leave the value that was written last.

### Items Dictionary

The `Items` dictionary is a key-value collection (`IDictionary<string, object>`) for sharing state between handlers in the same pipeline. Use it when the key comes from outside the process, or when the value is a flag rather than an object. Prefer `Data` for anything with a type worth keying on. Both ends invent the string key independently, the cast is unchecked, and a rename in one stage becomes a runtime failure in another.

Event handlers running in parallel over one mediation may read and write `Items` concurrently, and may push audit scope state concurrently. Two handlers that race to set the same key leave the value that was written last.

Seed `Items` per call through the mediation settings object. `CommandMediationSettings.Items`, `QueryMediationSettings.Items`, and `EventMediationSettings.Items` are copied into the context when the mediation starts, so every stage sees the seeded values:

```csharp
var settings = new CommandMediationSettings
{
    Items = { ["TenantId"] = tenantId }
};

await commandMediator.SendAsync(command, settings, cancellationToken);
```

The context holds a copy. Writes a handler makes to `Items` during the mediation do not flow back into the settings object.

The following example passes a user ID from a pre-handler to a post-handler for auditing.

```csharp
// Pre-handler sets the user ID
public class UserContextPreHandler : ICommandPreHandler<CreateProductCommand>
{
    public Task PreHandleAsync(CreateProductCommand command, CancellationToken cancellationToken = default)
    {
        var userId = GetCurrentUserIdFromHttpContext(); // Your logic here
        AmbientExecutionContext.Current.Items["UserId"] = userId;
        return Task.CompletedTask;
    }
}

// Post-handler uses the user ID for auditing
public class AuditPostHandler : ICommandPostHandler<CreateProductCommand>
{
    public Task PostHandleAsync(CreateProductCommand command, object? result, CancellationToken cancellationToken = default)
    {
        if (AmbientExecutionContext.Current.Items.TryGetValue("UserId", out var userIdObj) && userIdObj is string userId)
        {
            _auditLogger.Log(userId, "Created a new product.");
        }
        return Task.CompletedTask;
    }
}
```

### Handled At

`HandledAt` is the instant the mediation started, read once from the `TimeProvider` the messaging module uses when the context is created. Every stage of one mediation observes the same instant, so a timestamp written by a guard and a duration measured by a post-handler share one clock reading. Advancing the clock mid-mediation does not move `HandledAt`. A nested mediation creates its own context and reads its own instant.

Handlers and guards that need the handled instant read `IExecutionContext.HandledAt` instead of writing a pre-handler that stamps a timestamp. The context already carries the instant, so a timestamp pre-handler duplicates it and adds a pipeline stage every message pays for.

```csharp
// Injected, in a handler or guard constructor.
var started = _context.HandledAt;

// Static, where dependency injection is unavailable.
var ambientStarted = AmbientExecutionContext.Current.HandledAt;
```

The default clock is `TimeProvider.System`, registered as a default port. A host registration of `TimeProvider` wins over that default, while an explicit `UseTimeProvider` call still overrides both. Register a test clock with `UseTimeProvider` to pin the instant:

```csharp
registry.AddMessaging(messaging =>
{
    messaging.UseTimeProvider(fakeClock);
});
```

### Execution Identity

`Identity` is who the mediation runs for: the calling principal and the tenant the work belongs to. Guards, handlers, audit actor resolution, and reactions read the caller from the pipeline instead of from a property every message carries. The mediator resolves one `ExecutionIdentity` per mediation and exposes it as `IExecutionContext.Identity`, which defaults to `ExecutionIdentity.Anonymous` on contexts that predate it.

An identity carries a `ClaimsPrincipal? Principal`, a `string? TenantId`, and `HasTenant`, which reports whether a tenant is known. `ExecutionIdentity.Anonymous` has neither. `ExecutionIdentity.For(principal, tenantId)` builds one for a caller, and `ExecutionIdentity.ForTenant(tenantId)` builds one that carries only a tenant, as a durable dispatcher restores it from an envelope. A blank tenant builds `Anonymous`, so a missing tenant never arrives as an empty string a check would treat as a value.

`ExecutionIdentity.System` declares work the library starts itself, such as an outbox processor delivery or a recurring schedule firing. Like `Anonymous` it carries no principal and no tenant. `IsSystem` distinguishes the two: `Anonymous` means no caller is known, while `System` means the mediation runs as the system.

Resolution order, first match wins:

1. The identity passed on the mediation request. The semantic mediators copy it from `CommandMediationSettings.Identity`, `QueryMediationSettings.Identity`, and `EventMediationSettings.Identity`, so set it when the caller is known only at the call site, such as a job that runs on behalf of one tenant:

```csharp
var settings = new CommandMediationSettings
{
    Identity = ExecutionIdentity.ForTenant(tenantId)
};

await commandMediator.SendAsync(command, settings, cancellationToken);
```

Each settings type also offers a `ForTenant` factory for the tenant-only case: `CommandMediationSettings.ForTenant(tenantId)`, `QueryMediationSettings.ForTenant(tenantId)`, and `EventMediationSettings.ForTenant(tenantId)` return settings with `Identity` set from `ExecutionIdentity.ForTenant(tenantId)`. A blank tenant builds `Anonymous`, so a missing tenant never arrives as an empty string.

2. The identity of the enclosing mediation, read as `AmbientExecutionContext.GetCurrentOrDefault()?.Identity`, when it is not `Anonymous`. A nested mediation inherits the identity of its parent. A root mediation started by a boundary carries a cause instead of a parent, so it never inherits and uses the identity its entry point declares.
3. The `IExecutionIdentityProvider` resolved from the dispatch scope, when the host registered one. The host supplies the ambient caller: ASP.NET Core reads `HttpContext.User` and a tenant claim, and a worker reads its own job context. See [ASP.NET Core Execution Identity](../integrations/aspnetcore-execution-identity.md).
4. `ExecutionIdentity.Anonymous`.

The provider resolves from the dispatch scope, which is a sibling of the request scope rather than a child of it, so a request-scoped service reads as a fresh instance with no state inside the provider. An implementation that reads a request-scoped principal holder compiles and always observes the default, so every request silently resolves as `Anonymous`. In ASP.NET Core, bridge through `IHttpContextAccessor` instead: read the principal from `HttpContext.User` and the tenant from a claim, both of which stay available outside the request scope. An application that keeps the caller in its own request-scoped holder stamps the same values onto claims or the HTTP context so the provider reads them there.

Durable dispatchers restore the tenant only. They set `Identity = ExecutionIdentity.ForTenant(envelope.TenantId)` on the settings they build, so a reaction runs in the tenant of the fact that caused it. A principal is never persisted on an envelope. See [Tenancy](tenancy.md).

Each boundary that starts a root mediation declares the identity its work runs under. A recurring pass sends with the identity its registration computes through the `identity` factory on `AddRecurring`, or without an identity when none is given, in which case the provider or `Anonymous` applies. Tenant and batch source reads run under `RecurringCommandHostOptions.SourceIdentity`, which defaults to `ExecutionIdentity.System`.

Guards read the resolved identity without taking a dependency for it. `AuthorizationGuard<TMessage>` exposes `CurrentIdentity`, which returns the ambient identity or `Anonymous` outside a mediation. A guard that checks a permission or a tenant reads the caller there instead of from a property every message carries. Completion handlers read the resolved identity from `MessageCompletionContext.Identity` rather than ambient state.

### Message Type, Enclosing Mediation, and Cause

`MessageType` is the runtime type of the message the mediation handles. `Parent` is the execution context of the enclosing mediation, or `null` for a root mediation. A root mediation is one that starts with no ambient context: an application call, an outbox processor delivery, immediate dispatch, an inbox delivery, a recurring pass, or a domain event published in process. A handler that sends or publishes another message starts a nested mediation whose parent is the handler's own context.

```csharp
IExecutionContext? parent = AmbientExecutionContext.Current.Parent;
Type? outerMessageType = parent?.MessageType;
```

Walking `Parent` gives the chain of synchronous calls that led to the current one. Nesting rules read that chain before a nested mediation starts, and authorization policies read it to admit a call from a named enclosing message. Both are default interface members that return `null`, so a custom context that does not track them keeps compiling.

`Cause` is the committed fact that caused a root mediation, carried as data in a `MediationCause` with a correlation id, a causation id, and a `MediationCauseSource`. It is `null` for a nested mediation and for an application-started root. A boundary that starts a root mediation sets the cause on the mediation settings (`CommandMediationSettings.Cause`, `QueryMediationSettings.Cause`, `EventMediationSettings.Cause`). The mediator copies it into the created execution context and leaves `Parent` as `null`, even when an ambient scope exists. The mediation therefore never inherits ambient identity and never evaluates nesting rules: a root has no enclosing mediation to check against. `RootMediationScope` clears the ambient context around the boundary call and restores it afterwards, so processor delivery and immediate delivery observe identical lineage.

```csharp
MediationCause? cause = AmbientExecutionContext.Current.Cause;
string? correlation = cause?.CorrelationId;
string? causation = cause?.CausationId;
MediationCauseSource? source = cause?.Source;
```

The entry points that set a cause today are:

| Source | Reported by |
| --- | --- |
| `MediationCauseSource.Outbox` | The in-process outbox dispatcher, on both the processor path and the immediate path, because both deliver the same leased envelope through the same dispatcher. |
| `MediationCauseSource.Inbox` | The in-process inbox dispatcher. |
| `MediationCauseSource.DomainEvent` | A domain event published in process after the commit. |
| `MediationCauseSource.RecurringSchedule` | The recurring command pass. |
| `MediationCauseSource.Saga` | The saga orchestrator, for step commands. |

The enum also declares `ImmediateDispatch`; no current entry point sets it, because immediate outbox delivery reports `Outbox` through the same dispatcher as processor delivery. When the envelope carries no correlation or causation id, the dispatcher falls back to the envelope id, so a dispatched reaction always carries a cause: the envelope itself is the committed fact, and an unstamped envelope starts its own workflow.

### Nesting Rules

An `IMediationNestingRule` decides whether a message may be mediated inside another mediation. The mediator evaluates every registered rule before a nested mediation starts: when the ambient parent context is not `null`, it resolves the registered rules from the dispatch scope and evaluates each in registration order. A root mediation skips rule resolution entirely, so a composition without nesting rules pays nothing for them. The first denial throws `NestedMediationException` before the inner pipeline starts, so the denied message never reaches a guard, a handler, or the registry. The enclosing handler observes it as a fault from the nested call.

A rule receives a `MediationNestingContext` carrying the enclosing context and the inner message type. `Ancestors()` walks the enclosing mediations from the direct parent up to the root:

```csharp
public sealed class NoExportInsideImportRule : IMediationNestingRule
{
    public Verdict Evaluate(MediationNestingContext context)
    {
        foreach (var ancestor in context.Ancestors())
        {
            if (ancestor.MessageType == typeof(ImportArchiveCommand)
                && context.MessageType == typeof(ExportArchiveQuery))
            {
                return Verdict.Deny("an export cannot run inside an import.");
            }
        }

        return Verdict.Allow;
    }
}
```

`NestedMediationException` carries `OuterMessageType`, `InnerMessageType`, a human-readable `Reason`, and an optional machine-readable `Code` a boundary can switch on. The message names both message types. `OuterMessageType` is the message type of the nearest enclosing mediation that carries one, normally the direct parent; when an intermediate mediation stands between the inner message and the ancestor the rule objected to, `Reason` names that ancestor.

A boundary-started mediation carries a cause and no parent, so it skips rule evaluation even when an ambient mediation staged the envelope that caused it. A command sent from an outbox or inbox reaction is therefore not nested and stays allowed.

An application adds its own rules, such as an exemption that allows a named inner message under a named outer one, by registering them for collection resolution. The built-in command rule is registered through `CommandModuleBuilder.ForbidNestedCommands()`, which denies a command nested anywhere under another command with the code `commands.nested-command`. See [Command Module](commands.md).

### Suppressing Post-Handlers

`SuppressPostHandlers()` stops the post-handlers that have not run yet. Use it when the work turned out to be a no-op and the reactions to it should not fire.

```csharp
if (_ledger.AlreadyProcessed(message.PaymentId))
{
    AmbientExecutionContext.Current.SuppressPostHandlers();
    return Task.CompletedTask;
}
```

It does not stop the calling handler, and it does not change the outcome. The mediation still reports `MediationOutcome.Succeeded`, because the main handler ran.

To stop the pipeline **before** the work happens, implement a guard such as `ICommandGuard<TCommand>` and return a `Verdict`, or a shortcut such as `IQueryShortcut<TQuery, TResult>` and return a `Shortcut<TResult>`. Both are return values rather than context calls, so the compiler requires the decision and later stages cannot run by accident. See [The Handler Pipeline](handler-pipeline.md).

### Overriding the Result

The `MessageResult` property (`object? MessageResult { get; set; }`) on `IExecutionContext` serves two purposes:

#### Main Handler Result

The main handler's return value reaches the caller directly, so most handlers never touch this property. A shortcut supplies its result through the answer it returns rather than through `MessageResult`, so the compiler checks the value at the point of the decision.

#### Post-Handler Result Replacement

Post-handler methods return `Task`, which gives a post-handler no path to return a new result value to the caller. A post-handler can instead write a replacement result directly to `MessageResult`. After all post-handlers in the chain have executed, the mediator reads this property and, if it is non-null, returns it to the caller in place of the main handler's original result.

```csharp
public class EnrichResultPostHandler : ICommandPostHandler<MyCommand, Result<MyResponse>>
{
    public async Task PostHandleAsync(
        MyCommand message,
        Result<MyResponse>? messageResult,
        CancellationToken cancellationToken = default)
    {
        if (messageResult is { IsSuccess: true })
        {
            // Replace the result with an enriched version.
            AmbientExecutionContext.Current.MessageResult =
                messageResult.WithMetadata("enriched", true);
        }
    }
}
```

> Three details apply:
> - The mediator reads `MessageResult` once, after the final post-handler on the normal (non-aborted) flow. A non-null value replaces the main handler's result no matter which stage wrote it, so a pre-handler or main-handler write takes effect the same way a post-handler write does.
> - **Last write wins**: if multiple post-handlers write to `MessageResult`, the value present after the final post-handler executes is the one returned.
> - This feature applies to commands with results (`ICommand<TResult>`) and queries (`IQuery<TResult>`). It does **not** apply to void commands (`ICommand`) or events. Writing to `MessageResult` in those pipelines is silently ignored.

For a complete worked example, see [Overriding the Result from a Post-Handler](../getting-started/cookbook.md#recipe-overriding-the-result-from-a-post-handler) in the Cookbook.

## Best Practices

1.  **Prefer `Data` Over `Items`**: Key on the type when there is a type. Where you do use `Items`, define the keys as `const string` in a shared class so a typo fails at compile time rather than missing silently at runtime.
2.  **Scope**: The execution context is scoped to a single mediation call. It is not shared across different `SendAsync` or `PublishAsync` calls.
3.  **Avoid Overuse**: The context is for cross-cutting concerns. Core business data should always be part of the message contract itself.

## Next

Read [Tenancy](tenancy.md) for the declarations the identity is checked against. Read [Handler Priority](handler-priority.md) to order handlers within a stage, then [Handler Filtering](handler-filtering.md) to select handlers per call using the tags you read from the context.
