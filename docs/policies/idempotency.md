# Command Idempotency

Command idempotency claims each key once, then answers repeats without running the handler again. You declare the key on the command, and LiteBus records the claim in a store you register before the handler runs.

Prerequisites: [Commands](../mediation/commands.md), [The Handler Pipeline](../mediation/pipeline.md), and [Tenancy](tenancy.md).

## Why and When to Use

A client retries a payment request after a network timeout, a webhook provider redelivers an event, or an operator submits a form twice. Each retry carries the same intent, and running the handler again charges the card twice or applies the payment twice. Command idempotency makes the second delivery a repeat of the first delivery instead of a second execution.

You choose idempotency when the same message can arrive more than once and applying it twice is wrong. Declare it on commands that move money, reserve stock, or write durable state through an endpoint or a message consumer that can redeliver. Do not declare it on queries, and do not declare it on a command where every send is a new intent with a fresh key. Durable inbox acceptance has its own key on the envelope; this page covers commands mediated in the caller's process.

## Declare the Key

A definition class states the key for one command type:

```csharp
public sealed class ApplyPaymentCommandDefinition : IIdempotencyDefinition<ApplyPaymentCommand>
{
    public IdempotencyDeclaration Idempotency =>
        IdempotencyDeclaration.KeyedBy<ApplyPaymentCommand>(command => command.PaymentId.ToString());
}
```

The selector is a pure projection over the message. It reads fields and formats them, runs once per mediation, and cannot resolve services, because the declaration is created once at registration. The key defaults to a scope built from the message type's full name, so two message types never collide by accident. Set `Scope` when two types share one key space on purpose. A blank key or a blank scope raises `IdempotencyConfigurationException` instead of sharing one key space across every message.

When every command in a family carries its key in the same place, state the selector once for the family with a default declaration. A command that states its own declaration keeps it, because precedence stays definition, then attribute, then default, then convention:

```csharp
public interface IHasIdempotencyKey
{
    string IdempotencyKey { get; }
}

registry.AddMessaging(messaging => messaging
    .DeclareDefault<IHasIdempotencyKey, IdempotencyDeclaration>(
        IdempotencyDeclaration.KeyedBy<IHasIdempotencyKey>(message => message.IdempotencyKey)));
```

Some keys need a lookup before the key exists. A processor webhook carries a raw body and a signature, and the deduplication key is the provider event id that only exists after verification. Declare `KeyedByContext()` for that case and let a guard verify the payload and supply the key through `IExecutionContext.Data` as a `SuppliedIdempotencyKey`. Guards run before shortcuts, so the key is present when the idempotency shortcut claims it. A message declared this way that reaches the shortcut with no key in context raises `IdempotencyConfigurationException` naming the message type.

## Fingerprint the Content

The key alone cannot tell the same request from a different request reusing the key. A client that retries a payment with the same key but a changed amount is not repeating the first request, and answering it from the stored record would report the wrong payment as done. Add a fingerprint beside the key:

```csharp
public sealed class ApplyPaymentCommandDefinition : IIdempotencyDefinition<ApplyPaymentCommand>
{
    public IdempotencyDeclaration Idempotency =>
        IdempotencyDeclaration.KeyedBy<ApplyPaymentCommand>(command => command.PaymentId.ToString())
            .WithFingerprint<ApplyPaymentCommand>(command => $"{command.Amount}:{command.Currency}");
}
```

The first delivery stores the fingerprint with its claim. A repeat with a matching fingerprint is answered as already applied. A repeat with a different fingerprint is denied with the code `idempotency.fingerprint-mismatch`. A repeat that arrives while the first delivery still holds the claim is denied with `idempotency.in-flight`. Map the first code to 422 and the second to 409 at an HTTP boundary. Without a fingerprint, any repeat of the key is answered as already applied.

## Enable Idempotency and Register a Store

One call on the command builder registers the claim shortcut and the completion handler that settles the claim. Both ignore a command that declares no key, so one call covers every command and only declaring commands use it. The shortcut stage runs after guards and validators, so an unauthorized or malformed command cannot claim a key.

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| Register handlers and idempotency definitions | Required | No key is claimed and every delivery runs the handler |
| Call `EnableIdempotency()` on the command builder | Required | Declarations have no effect and repeats run again |
| Register one `IIdempotencyStore`, shipped or your own | Required | The store probe reports unhealthy and claiming faults at runtime |

```csharp
services.AddLiteBus(registry =>
{
    registry.AddMessaging(_ => { });

    registry.AddCommands(builder =>
    {
        builder.RegisterFromAssembly(typeof(ApplyPaymentCommand).Assembly);
        builder.EnableIdempotency();
        builder.UsePostgreSqlIdempotencyStore(store =>
            store.UseConnectionString(configuration.GetConnectionString("OrdersDb")!));
    });
});
```

| Store | Register with | Package |
| --- | --- | --- |
| PostgreSQL | `UsePostgreSqlIdempotencyStore(...)` | `LiteBus.Commands.Storage.PostgreSql` |
| Entity Framework Core | `UseEntityFrameworkCoreIdempotencyStore<TContext>(...)` | `LiteBus.Commands.Storage.EntityFrameworkCore` |
| SQLite | `UseSqliteIdempotencyStore(connectionString)` | `LiteBus.Commands.Storage.Sqlite` |
| Marten | `UseMartenIdempotencyStore(...)` | `LiteBus.Commands.Storage.Marten` |
| Tests | `InMemoryIdempotencyStore` | `LiteBus.Testing.Mediation` |

Claiming is atomic by insert. The store inserts the key and treats a primary-key violation as the refusal, so two concurrent deliveries cannot both read an empty store and both proceed. A store you write implements `IIdempotencyStore` with `TryClaimAsync`, `CompleteAsync`, and `ReleaseAsync`, and settles with the claim token the shortcut was granted, so a late settle after a takeover cannot complete or release another claimant's work.

An unsettled claim expires. A claimant that crashes without settling would block its key until an operator intervenes, so every shipped store takes the claim over for a new caller once the claim is older than five minutes by default. Keep the timeout longer than the slowest mediation that claims through the store, and keep it positive, because a zero or negative timeout makes every unsettled claim takeover-eligible at once. An applied key never expires. Removing old applied keys is a retention job with a retention period only you can choose.

`InMemoryIdempotencyStore` is a test double from `LiteBus.Testing.Mediation`. It forgets every key on restart, and a second process behind a load balancer shares nothing with the first, so both processes apply the same message. Use it in tests, where its `ClaimTimeout` and an injected `TimeProvider` drive the takeover deterministically, and use a durable store in production-shaped composition.

## Prefix Keys with the Tenant

The mediation tenant prefixes the stored key when the mediation carries one. The tenant comes from the execution identity at `IExecutionContext.Identity.TenantId`, supplied through `CommandMediationSettings.Identity` or an `IExecutionIdentityProvider` you register. When the identity has no tenant, LiteBus reads the trace tenant entry in `CommandMediationSettings.Items` instead. Tenant, scope, and key segments are escaped before they are joined, so two distinct triples never produce one stored key. Without a tenant prefix, two tenants sending one key string for one command share a store row, and one tenant's repeat can be answered with the other tenant's stored result.

## Replay the Result to a Repeat

A repeat can replay the first result only when the first attempt recorded one. Set `ReplayResult = true` on a keyed declaration for a result-producing command whose caller needs the same answer twice, such as an endpoint a client retries:

```csharp
public sealed class SettlePaymentCommandDefinition : IIdempotencyDefinition<SettlePaymentCommand>
{
    public IdempotencyDeclaration Idempotency =>
        IdempotencyDeclaration.KeyedBy<SettlePaymentCommand>(command => command.PaymentId.ToString())
            with { ReplayResult = true };
}
```

Leave `ReplayResult` off for a command with no result and for a redelivered command nobody waits on, because replay stores a serialized copy of every result. Two checks report a keyed result-producing command that omits it. The `LB1032` analyzer reports a direct keyed declaration at build time, unless a custom typed shortcut ahead of the built-in one covers the command. When `EnableIdempotency()` is active, startup composition validation reads the resolved declaration and fails with `LiteBusConfigurationException` naming every offending command. Without replay and without a custom shortcut, a repeat raises `PipelineContractException` instead of inventing a default answer. A `KeyedByContext()` declaration that replays results should also set a fingerprint, because without one any repeat of the key is answered with the stored result.

## Release a Claim on a Transient Success

Some handlers commit durable state and still leave the key free for a retry. A payment handler whose gateway times out records that a charge attempt is pending reconciliation, then returns a normal result saying the outcome is unknown. Throwing would roll the unit of work back and lose that record, and marking the key applied would lock the key to a transient result forever. Release the claim on a succeeded mediation instead, through a declaration predicate or a call from the handler:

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

The predicate runs against the mediation result during settlement. When it returns `true`, LiteBus skips result serialization, releases the claim, and still commits the unit of work, so a retry with the same key runs the handler again. When the predicate returns `false`, the claim settles as applied and a later repeat replays the settled answer. The wrapper checks the result type first, so a `null` result or a result of another type evaluates to `false` rather than throwing.

A handler that decides inside its own logic requests the same release through the execution context:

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

`ReleaseIdempotencyClaim()` keeps the `Succeeded` outcome, so the unit of work commits normally, unlike throwing. Calling it when no claim was granted for the mediation is a safe no-op. Both forms apply only on a succeeded outcome.

## Settlement Against the Unit-of-Work Commit

The claim and the change belong in one transaction when the store writes through your unit of work. The Entity Framework Core store writes through the application context and settles inside that transaction, before the commit. The PostgreSQL, Marten, and SQLite stores open their own connection or session and implement `ISeparatelyCommittedIdempotencyStore`, so LiteBus settles those keys after `CommitAsync` returns. When the commit throws, LiteBus releases the claim and rethrows the commit exception unchanged, so the retry runs the handler again. A post-commit settle that keeps failing is retried three times with short backoff, then logged with a warning naming the key without failing the committed mediation. Inside a command batch, every pending claim settles after the batch ends, and two commands in one batch that resolve to the same scoped key stop the batch with the code `litebus.batch.duplicate_idempotency_key`.

| Mediation outcome | Effect on the key |
| --- | --- |
| `Succeeded` | Marked applied, or released when the predicate matches or the handler called `ReleaseIdempotencyClaim()` |
| `Answered` | Released when this mediation claimed the key, left alone when it answered a repeat |
| `Denied`, `Invalid` | Left alone, because no claim was granted to this mediation |
| `Failed`, `Canceled` | Released, so the retry runs the handler again |

Only the mediation granted a key settles it. The shortcut records the granted key and its claim token in execution-context data, and the completion handler settles with that token without re-running the selectors, so a handler that mutates the message cannot turn its own success into a resolution failure.

## Next

- [Tenancy](tenancy.md) for how the tenant reaches the execution identity and prefixes the key.
- [Durable Inbox](../durable-messaging/inbox.md) for envelope-level keys on broker-delivered commands.
- [The Handler Pipeline](../mediation/pipeline.md) for the shortcut and completion stages behind claiming and settling.
