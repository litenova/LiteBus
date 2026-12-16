# In-Process Idempotency

A command declares the key that identifies it, LiteBus claims that key before the handler runs, and a repeat is answered without running the work again. This page is about commands mediated in the caller's process. The durable inbox and outbox have their own idempotency, described in [Reliable Messaging Semantics](../reliable-messaging/semantics.md).

Read [Message Definitions](message-definitions.md) first. Idempotency is declared the same way an audit position is.

## Library Support for Idempotency

Every application that mediates a command twice rediscovers the same three things. The key has to come from the message, because two deliveries of one intent are the same message and nothing else about them is stable. The claim has to be atomic, and the only reliable way to get that is to let the storage engine refuse the duplicate rather than reading first and writing second. A failed attempt has to release the key, or a transient error turns the retry into a false repeat.

The shortcut stage is where the answer lives: a declaration states the key, and a store contract states where the key is remembered.

## Declaring the Key

```csharp
public sealed class ApplyPaymentCommandDefinition : IIdempotencyDefinition<ApplyPaymentCommand>
{
    public IdempotencyDeclaration Idempotency =>
        IdempotencyDeclaration.KeyedBy<ApplyPaymentCommand>(command => command.PaymentId.ToString());
}
```

The selector is a pure projection over the message: it reads fields and formats them. It runs once per mediation and cannot resolve services, because a declaration is created once at registration. When deriving the key needs services, declare `KeyedByContext()` and let a guard supply it.

The key alone cannot tell the same request from a different request reusing the key. An HTTP client that retries a payment with the same idempotency key but a changed amount is not repeating the first request, and answering it from the stored record would report the wrong payment as done. `WithFingerprint` projects a fingerprint from the message content alongside the key:

```csharp
public sealed class ApplyPaymentCommandDefinition : IIdempotencyDefinition<ApplyPaymentCommand>
{
    public IdempotencyDeclaration Idempotency =>
        IdempotencyDeclaration.KeyedBy<ApplyPaymentCommand>(command => command.PaymentId.ToString())
            .WithFingerprint<ApplyPaymentCommand>(command => $"{command.Amount}:{command.Currency}");
}
```

The first delivery stores the fingerprint with its claim. A repeat with a matching fingerprint is answered as already applied. A repeat with a different one is denied with `idempotency.fingerprint-mismatch`, so the caller learns the key is taken rather than receiving another request's answer. Without a fingerprint, any repeat of the key is answered as already applied.

## Declaring Keys for a Family of Commands

A definition per command states the key once per command. When every command in a family carries its key in the same place, state it once for the family. Declare an interface for the key, then a default against it:

```csharp
public interface IHasIdempotencyKey
{
    string IdempotencyKey { get; }
}

registry.AddMessaging(messaging => messaging
    .DeclareDefault<IHasIdempotencyKey, IdempotencyDeclaration>(
        IdempotencyDeclaration.KeyedBy<IHasIdempotencyKey>(message => message.IdempotencyKey)));
```

A concrete command implementing `IHasIdempotencyKey` is then keyed by its own `IdempotencyKey` property, because the selector runs against the concrete command. A default applies only to messages assignable to its scope, so commands outside the family stay undeclared. A command that states its own idempotency position keeps it: precedence stays definition, then attribute, then default, then convention.

A convention derives the same key from the message type instead of stating it for a scope:

```csharp
registry.AddMessaging(messaging => messaging
    .DeclareConvention<IdempotencyDeclaration>(messageType =>
        typeof(IHasIdempotencyKey).IsAssignableFrom(messageType)
            ? IdempotencyDeclaration.KeyedBy<IHasIdempotencyKey>(message => message.IdempotencyKey)
            : null));
```

It returns a keyed declaration for a message implementing the interface and null otherwise. Returning null is how a convention states that it does not apply, and the message stays undeclared. A message that records an exemption from `IdempotencyDeclaration` is left alone, because an exemption is a decision that the message deliberately states nothing. The convention runs once per registered message at composition, after every module has registered its messages and before declaration requirements are checked, so a derived key satisfies a requirement.

Use a default when the family shares one selector. Use a convention when the derivation checks the type first, or when some messages in the scanned set carry no key. See [Message Definitions](message-definitions.md#deriving-a-value-from-the-message-type) for the full precedence and the audit-action convention beside this one.

## Keys That Need Services

Some keys cannot be projected from the message. A processor webhook carries a raw body and a signature and nothing else, deliberately, so that nothing unverified reaches a decision. Its deduplication key is the provider's event id, which can only be known after the signature is checked and the body is parsed. That is a lookup, and a lookup needs services.

Declare the message with `KeyedByContext()` and resolve the key in a guard. The pre stage runs guards before shortcuts, so the key is present when the idempotency shortcut reads it:

```csharp
public sealed class ProcessorWebhookCommandDefinition : IIdempotencyDefinition<ProcessorWebhookCommand>
{
    public IdempotencyDeclaration Idempotency =>
        IdempotencyDeclaration.KeyedByContext() with { Scope = "processor-webhook" };
}

public sealed class VerifyProcessorWebhookGuard : ICommandGuard<ProcessorWebhookCommand>
{
    private readonly IProcessorWebhookVerifier _verifier;
    private readonly IExecutionContext _context;

    public VerifyProcessorWebhookGuard(IProcessorWebhookVerifier verifier, IExecutionContext context)
    {
        _verifier = verifier;
        _context = context;
    }

    public async Task<Verdict> DecideAsync(
        ProcessorWebhookCommand message,
        CancellationToken cancellationToken = default)
    {
        var verified = await _verifier.VerifyAsync(message.RawBody, message.SignatureHeader, cancellationToken);

        if (verified is null)
        {
            return Verdict.Deny("the webhook signature did not verify");
        }

        _context.Data.Set(new SuppliedIdempotencyKey(verified.EventId));
        return Verdict.Allow;
    }
}
```

The key is read once and reused by both the shortcut that claims it and the completion handler that settles it, so the expensive verification happens once per mediation rather than once per stage. This is why the key is supplied rather than resolved through a container-registered provider. A provider would be invoked by each stage independently, paying the cost twice and, if it were not perfectly deterministic, writing a different key at each stage.

A message declared this way that reaches the shortcut with no key in context raises `IdempotencyConfigurationException` naming the message type. The pipeline reports this misconfiguration instead of substituting a generated key. A generated fallback would make every delivery of the same intent look distinct, so the store would accept them all and the declaration would appear to work while doing nothing.

| Member | Meaning |
| --- | --- |
| `KeySelector` | Projects the key from the message. Required. |
| `FingerprintSelector` | Projects the content fingerprint from the message. Absent by default; set it with `WithFingerprint`. |
| `Scope` | Prefixes the key. Defaults to the message full type name, so two message types never collide by accident, including two types with one simple name and two closed generics. Set it when two types share a key space on purpose. A blank scope raises `IdempotencyConfigurationException`. |
| `ReplayResult` | Whether a repeat replays the result the first attempt produced. Off by default. A keyed result-producing command without it is reported by `LB1032` at build time and fails startup validation when idempotency is enabled, unless a custom typed shortcut runs ahead of the built-in one. |
| `ReleaseClaimPredicate` | Whether a succeeded mediation releases its claim instead of marking the key applied. Absent by default; set it with `ReleaseClaimWhen`. |

A blank key raises `IdempotencyConfigurationException` rather than being used. Every message with a blank key shares one key space, so the first would answer all the others.

The mediation tenant prefixes the stored key when the mediation carries one. The tenant comes from the execution identity (`IExecutionContext.Identity.TenantId`): pass `CommandMediationSettings.Identity`, or register an `IExecutionIdentityProvider` that reads it from the caller (see [Tenancy](tenancy.md)). When the identity has no tenant, the trace tenant entry `CommandMediationSettings.Items[MessageTraceContextKeys.TenantId]` is read instead. Two integrations set it for you: inbox replay restores the stored envelope tenant into the identity, and the ASP.NET Core filter resolves it through `TenantResolver` (see [ASP.NET Core Idempotency Key](../integrations/aspnetcore-idempotency-key.md)). Without a tenant scope, two tenants sending one key string for one command share a store row, and one tenant's repeat is answered with the other's stored result whenever the fingerprints match or either side carries none. Tenant, scope, and key segments are escaped before they are joined, so no two distinct triples produce one stored key.

## Enabling Idempotency

```csharp
services.AddLiteBus(registry =>
{
    registry.AddMessaging(_ => { });

    registry.AddCommands(builder =>
    {
        builder.RegisterFromAssembly(typeof(ApplyPaymentCommand).Assembly);
        builder.EnableIdempotency();
    });
});
```

That registers two shortcuts and one completion handler, all of which ignore a command declaring nothing, so one call covers the axis and only the declaring commands use them. Enabling idempotency also registers a startup composition validation for result-producing commands, described under [Commands That Produce a Result](#commands-that-produce-a-result). The shortcut stage runs after guards and validators, so an unauthorized or malformed command cannot claim a key.

You supply the store, or register a shipped one: `commands.UsePostgreSqlIdempotencyStore(...)` from `LiteBus.Commands.Storage.PostgreSql` (see [PostgreSQL Idempotency Store](../integrations/commands-postgresql-idempotency-store.md)), `commands.UseMartenIdempotencyStore(...)` from `LiteBus.Commands.Storage.Marten`, `commands.UseSqliteIdempotencyStore(...)` from `LiteBus.Commands.Storage.Sqlite`, or `commands.UseEntityFrameworkCoreIdempotencyStore<TContext>(...)` from `LiteBus.Commands.Storage.EntityFrameworkCore`. The `litebus.idempotency.store` probe reports `Unhealthy` when idempotency is enabled and no `IIdempotencyStore` is registered.

## Writing the Store

```csharp
public interface IIdempotencyStore
{
    Task<IdempotencyClaim> TryClaimAsync(string key, string? fingerprint, CancellationToken cancellationToken = default);
    Task CompleteAsync(string key, string claimToken, string? payload, CancellationToken cancellationToken = default);
    Task ReleaseAsync(string key, string claimToken, CancellationToken cancellationToken = default);
}
```

Two rules decide whether the store is correct.

1. Claim by insert, not by read. `TryClaimAsync` must be atomic, and the way to get that is to insert the key and treat a primary-key violation as the refusal. Reading first and writing second loses the race idempotency exists to win, because two concurrent deliveries both read nothing and both proceed.

2. Claim inside the transaction that applies the change. A key claimed in one transaction and a change written in another can come apart. A crash between them leaves a key claimed for work that never happened, and the retry is answered as already applied. Write the claim through the same unit of work the handler writes through and let it commit both. See [Auditing](auditing.md#making-a-record-atomic-with-its-change) for where that commit goes. The shape is the same, and the completion handler that settles the claim runs at `HandlerPriorities.Persistence`, which is before an application's commit at `HandlerPriorities.UnitOfWork`.

That second rule describes a store that writes through the application's unit of work. A store that opens its own connection or session and commits it itself, as the shipped PostgreSQL, Marten, and SQLite stores do, cannot settle inside the application's transaction. Such a store implements `ISeparatelyCommittedIdempotencyStore`, and LiteBus settles its keys after the commit instead, as [Settlement Order Against the Unit-of-Work Commit](#settlement-order-against-the-unit-of-work-commit) describes.

Four answers cover what a claim can meet. `Granted` runs the message and `AlreadyCompleted` answers the repeat from the stored record. `InFlight` refuses a delivery whose key another delivery still holds, and `FingerprintMismatch` refuses a repeat whose fingerprint differs from the stored one. Both end the mediation as `Denied`, so `TrySendAsync` returns the denial and `SendAsync` raises `LiteBusMessageDeniedException`. Anything else is a broken store, and the shortcut reports it as `PipelineContractException` naming the store rather than running the handler without a recorded claim.

Every grant carries a claim token fenced into the stored row. The completion handler settles with the token the shortcut was granted, and the store completes or releases only while the stored claim still carries it. A settle that arrives after a claim-timeout takeover is a no-op. A late completion cannot mark the new claimant's work applied, a late release cannot free its live claim, and completing a key the caller does not hold stores nothing.

The denial carries a machine-readable code from `IdempotencyRefusalCodes`: `idempotency.in-flight` for a claim still running, `idempotency.fingerprint-mismatch` for a key reused with different content. An HTTP boundary maps them the way the IETF Idempotency-Key header draft does. Return 409 Conflict for in-flight, telling the client to retry after the first delivery settles, and 422 Unprocessable Content for a mismatch, telling the client the request itself must change because the key already identifies other content.

Nothing expires an applied key. A store that grows forever is a storage problem with a storage answer: a retention job. Only you know how long a repeat is still plausible.

An unsettled claim is different. A claimant that crashes without settling would block its key until an operator intervenes, so a store takes the claim over for a new caller once it is older than the store's claim timeout, five minutes by default on every shipped store. Keep the timeout longer than the slowest mediation that claims through the store, so a live claimant always settles first. The timeout must be positive. Zero or negative is rejected when the store is built, because it would make every unsettled claim immediately takeover-eligible.

`InMemoryIdempotencyStore` in `LiteBus.Testing.Mediation` is a test double, and it is shipped from the testing package on purpose. It forgets everything on restart, and a second process behind a load balancer shares nothing with the first, so both apply the same message. Idempotency is a property of the whole system, and a per-process store cannot provide it.

The double still answers like a durable store. A held key reports in-flight until its claim outlasts `ClaimTimeout`, and an applied key compares fingerprints. Pass a controlled `TimeProvider` and a short timeout to drive the takeover deterministically in tests.

## Settlement Order Against the Unit-of-Work Commit

The completion handler that settles the claim runs before the application's commit, so for a store that commits its own writes, `CompleteAsync` lands before `IUnitOfWork.CommitAsync`. When that commit then throws, the key is marked complete with no data behind it. The caller sees the commit exception and retries with the same key, the retry is answered as a repeat, and the write is lost while the caller believes it succeeded.

Moving every settlement after the commit would break the other kind of store. A store that writes through the application's unit of work settles inside the application's transaction, and a settlement after the commit lands in a transaction that has already closed, so the key is never recorded and repeats run again once the claim times out. The store has to declare which kind it is. `ISeparatelyCommittedIdempotencyStore` is that declaration: an empty marker interface extending `IIdempotencyStore`, implemented by a store whose `CompleteAsync` and `ReleaseAsync` open their own connection, session or transaction and commit it themselves. Implementing it is a one-line change to the store's declaration; the interface adds no members. Three shipped stores implement it: `PostgreSqlIdempotencyStore`, `MartenIdempotencyStore`, and `SqliteIdempotencyStore`. `EfCoreIdempotencyStore<TContext>` writes through the application's context and leaves the marker off. An application store that writes through the application's unit of work leaves it off and keeps the order it always had.

| Store | Unit of work registered | When the claim settles |
| --- | --- | --- |
| Without the marker | Yes or no | At `HandlerPriorities.Persistence`, before the commit, inside the transaction |
| With the marker | Yes | After `CommitAsync` returns, from the unit-of-work step |
| With the marker | No | At `HandlerPriorities.Persistence`, as today; there is no commit to wait for |

For a marked store with a unit of work, the completion handler does not settle. It records the pending settlement, the `ClaimedIdempotencyKey`, the outcome, and the serialized replay payload when `ReplayResult` is set, for the unit-of-work step. That step calls `CompleteAsync` after `CommitAsync` returns. When `CommitAsync` throws, it calls `ReleaseAsync` and then rethrows the commit exception unchanged, so the retry runs the handler again instead of being answered as a repeat. A mediation that did not succeed releases a marked store's claim immediately, as today; there is nothing to wait for.

A post-commit `CompleteAsync` that throws is retried up to three times with a short fixed backoff of about 50, 100 and 200 milliseconds. If it still fails, LiteBus logs a warning naming the key and does not fail the mediation, because the data is already committed. The key stays claimed until the store's claim timeout, after which a repeat runs the handler again. That window between the commit and the claim timeout is the cost of committing the data and the key in two separate transactions: a crash or an outage in between leaves committed data whose key is still only claimed, and the next repeat after the timeout re-applies it. Watch for the warning in your logs; a store that stays unreachable turns every committed command into a future re-run.

A succeeded mediation that releases its claim follows the same timing with a release in place of a completion. For a marked store with a unit of work, the pending settlement records the release decision, the unit-of-work step commits first and then releases with the same post-commit retry rule, and a release that exhausts its retries logs a warning naming the key without failing the already committed mediation. When `CommitAsync` throws, the deferred release still runs and the commit exception is rethrown unchanged. For a store without the marker, or with no unit of work registered, the release runs at `HandlerPriorities.Persistence` in the completion handler, as the table above describes for a completion.

## Commands That Produce a Result

A repeat can only be answered with a value if the first attempt recorded one. Set `ReplayResult` and the first attempt hands the serialized result to the store to keep:

```csharp
public sealed class SettlePaymentCommandDefinition : IIdempotencyDefinition<SettlePaymentCommand>
{
    public IdempotencyDeclaration Idempotency =>
        IdempotencyDeclaration.KeyedBy<SettlePaymentCommand>(command => command.PaymentId.ToString())
            with { ReplayResult = true };
}
```

Without it, a repeated result-producing command raises `PipelineContractException` naming the fix. LiteBus will not invent an answer. Returning `default` would hand the caller a zero or a null that looks like a real result. A command declared with `KeyedByContext` that replays results should also set a fingerprint with `WithFingerprint`. Without one, any repeat of the key is answered with the stored result, even a different request reusing a predictable key.

Turn replay on for a command whose caller needs the same answer twice, such as an endpoint a client retries. Leave it off for a redelivered command nobody is waiting on, and for a command with no result, where there is nothing to replay.

Two checks report a missing `ReplayResult` before any duplicate delivery. The `LB1032` analyzer reports a direct keyed declaration for an `ICommand<TResult>` that omits `ReplayResult = true` at build time, unless a custom typed `IMessageShortcut<TCommand, TResult>` covers the command; see [Missing Idempotency Replay Result](../catalog/analyzers/idempotency-replay-result.md). When `EnableIdempotency()` is active, startup composition validation inspects every registered concrete result command whose resolved declaration is a `KeyedIdempotencyDeclaration` with `ReplayResult` set to `false`, and fails with `LiteBusConfigurationException` naming every offending command. The startup check reads the resolved declaration, so it covers declarations produced by a default, a convention, a catalog, or a helper, not only direct creations. A command passes startup validation when a custom typed shortcut runs ahead of `IdempotentCommandShortcut<TCommand, TCommandResult>` in the effective shortcut order, or when the built-in typed shortcut is absent; a custom shortcut registered behind the built-in one does not pass. If a custom shortcut ahead of the built-in one returns `Shortcut.None` for a repeat, the runtime guard still raises `PipelineContractException` rather than inventing an answer.

## Releasing a Claim on a Transient Success

Some handlers must commit durable state and still leave the key free for a retry. A payment handler whose gateway times out records that an unanswered charge attempt is pending reconciliation, then returns a normal result saying the outcome is unknown. Throwing to release the key would roll the unit of work back and lose that record, and marking the key applied would lock the key to a transient result forever. A succeeded mediation can release its claim instead, through a declaration predicate or an imperative call from the handler.

Declare the predicate on the keyed declaration with `ReleaseClaimWhen<TResult>`:

```csharp
public sealed record ChargePaymentCommand(string ChargeId) : ICommand<ChargeOutcome>;

public sealed record ChargeOutcome(bool OutcomeUnknown, string Reference);

public sealed class ChargePaymentCommandDefinition : IIdempotencyDefinition<ChargePaymentCommand>
{
    public IdempotencyDeclaration Idempotency =>
        IdempotencyDeclaration.KeyedBy<ChargePaymentCommand>(command => command.ChargeId)
            .ReleaseClaimWhen<ChargeOutcome>(outcome => outcome.OutcomeUnknown)
            with { ReplayResult = true };
}
```

The predicate runs against the mediation result during settlement. The wrapper checks the result type first, so a `null` result or a result of another type evaluates to `false` rather than throwing, which lets a family-wide default match a shared result marker interface. When the predicate returns `true`, LiteBus skips result serialization, releases the claim, and still commits the unit of work, so a retry with the same key runs the handler again. When the predicate throws, the claim is released and the exception propagates to the caller. `ReplayResult = true` still records the result of a non-transient success, so a later repeat replays the settled answer.

A handler that decides inside its own logic can request the same release imperatively through the extension method on `IExecutionContext`:

```csharp
public sealed class ChargePaymentCommandHandler : ICommandHandler<ChargePaymentCommand, ChargeOutcome>
{
    private readonly IPaymentGateway _gateway;
    private readonly IExecutionContext _executionContext;

    public ChargePaymentCommandHandler(IPaymentGateway gateway, IExecutionContext executionContext)
    {
        _gateway = gateway;
        _executionContext = executionContext;
    }

    public async Task<ChargeOutcome> HandleAsync(ChargePaymentCommand message, CancellationToken cancellationToken = default)
    {
        var outcome = await _gateway.ChargeAsync(message.ChargeId, cancellationToken).ConfigureAwait(false);

        if (outcome.IsUnknown)
        {
            _executionContext.ReleaseIdempotencyClaim();
        }

        return new ChargeOutcome(outcome.IsUnknown, outcome.Reference);
    }
}
```

`ReleaseIdempotencyClaim()` is `IdempotencyExecutionContextExtensions.ReleaseIdempotencyClaim` in `LiteBus.Messaging.Abstractions`, called on the injected `IExecutionContext`. It preserves `MediationOutcome.Succeeded`, so the unit of work commits normally, unlike throwing. Calling it when no claim was granted for the mediation is a safe no-op. The declaration predicate and the imperative call are consulted only on a `Succeeded` outcome; every other outcome settles exactly as before. See [Execution Context](../catalog/mediator/execution-context.md) for the context surface.

## What Happens on Each Path

| Mediation outcome | Effect on the key |
| --- | --- |
| `Succeeded` | Marked applied, with the serialized result when `ReplayResult` is set; released instead when the declaration predicate matches or the handler called `ReleaseIdempotencyClaim()`, so the retry runs again |
| `Answered` | Released when this mediation claimed the key before a later shortcut answered; left alone when the shortcut answered a repeat without claiming |
| `Denied`, `Invalid` | Left alone: a guard or validator denial never claimed, and an in-flight or mismatch denial holds no claim either, so there is nothing to settle |
| `Failed`, `Canceled` | Released, so the retry runs |

Only the mediation that was granted the key settles it. The shortcut records each granted key in execution-context data, and the completion handler completes or releases that recorded key. A mediation that never claimed, because it was denied, invalid, answered as a repeat, or denied as in-flight or mismatched, settles nothing, so it can never delete another delivery's in-flight claim. The record carries the token fencing the grant, and the completion handler settles with it without re-running the key or fingerprint selectors, so a handler that mutates the message cannot turn its own success into a resolution failure.

Release is what makes a transient failure survivable. Keeping the key claimed after a database timeout would make the retry a false repeat, which is the opposite of what idempotency is for.

## Idempotency Keys in a Command Batch

Inside a command batch (`ICommandBatchMediator.SendManyAsync` or `TrySendManyAsync`), the completion handler never settles per command, for any store, marked or not. Each command's pending settlement is added to the batch context, and the batch settles every pending claim after the batch ends. For an unmarked store, `CompleteAsync` for every pending claim runs before the batch `CommitAsync`, inside the transaction, as the settlement order above requires. For a marked store, `CompleteAsync` runs after `CommitAsync` returns, with the same retry and logging rule. On rollback, `ReleaseAsync` runs for every pending claim, for both kinds of store, so rerunning the batch executes every handler again. See [Command batches](../catalog/mediator/command-batches.md) for the batch execution order.

A release decision made inside a batched command settles the same way, per command. Each pending settlement records whether its claim releases or completes, so one command in a batch can release a transient success while another completes. For an unmarked store, the batch releases the transient claim and completes the others before `CommitAsync`. For a marked store, the batch commits first, then releases the transient claim with the post-commit retry rule while the completed claims settle with `CompleteAsync` under the same rule; a post-commit release that exhausts its retries logs a warning naming the key and does not fail the committed batch.

Two commands in one batch must not resolve to the same scoped idempotency key. The second one stops the batch with a refusal whose code is `litebus.batch.duplicate_idempotency_key` (`IdempotencyRefusalCodes.DuplicateKeyInBatch`), and the batch rolls back. The batch detects it from its pending claims before calling `TryClaimAsync` for the second command, so the refusal does not depend on the store's in-progress answer.

## Keying an Outbox Message by the Command's Key

When a command handler enqueues follow-up events, those envelopes can share the command's idempotency key instead of inventing their own. The durable `Idempotency.FromCommandKey` (in `LiteBus.Messaging.Abstractions.DurableMessaging`) reads the key the shortcut granted the in-flight command and returns it as durable `Keyed` metadata. Pass a suffix when one command enqueues several events so each envelope keys distinctly.

```csharp
public async Task HandleAsync(ApplyPaymentCommand message, CancellationToken cancellationToken = default)
{
    var receipt = await _outbox.EnqueueAsync(
        OutboxEnqueueItem<PaymentAppliedEvent>.From(
            new PaymentAppliedEvent { PaymentId = message.PaymentId },
            OutboxEnqueueMetadata.Immediate with
            {
                Idempotency = Idempotency.FromCommandKey("applied"),
            }),
        cancellationToken).ConfigureAwait(false);
}
```

This is explicit and opt-in. Nothing reads the granted key unless the handler calls `FromCommandKey`. The call throws `InvalidOperationException` outside a keyed command's mediation, either because the command declares no idempotency key or because no mediation scope exists, so a key is never invented silently.

## Next

Read [The Handler Pipeline](handler-pipeline.md) for the shortcut and completion stages behind this feature, [Handler Priority](handler-priority.md#the-reserved-framework-window) for how the claim settlement is ordered against your commit, and [command batches](../catalog/mediator/command-batches.md) for how keys settle inside a batch.
