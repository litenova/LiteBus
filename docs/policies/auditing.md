# Auditing

Auditing records who acted, what happened, and how each mediation ended, including refusals and failures. You declare the audit position once per message, and LiteBus writes the record at the completion stage on every path.

Prerequisites: [Commands](../mediation/commands.md) and [The Handler Pipeline](../mediation/pipeline.md).

## Why and When to Use

A security review opens with a different question from an incident review. Incident review asks what the software did, and a diagnostic log answers it. Audit review asks who is answerable for an action, including actions that were refused before anything changed. A refused order cancellation changes no state, so a domain event stream contains nothing to derive the attempt from. Writing audit records inside a handler has the same gap: authorization refuses before the handler runs, and a post-handler never runs when the handler throws, so a handler-written trail records successes only.

LiteBus writes the record in a completion handler, which runs when the mediation ends on every path: success, early answer, refusal, invalid input, failure, and cancellation. The completion context is not cancellable, so even a cancelled mediation leaves a record. That placement is the reason the trail is trustworthy, so keep the three streams separate:

| Stream | Records | Read by |
| --- | --- | --- |
| Diagnostic log | What the software did | Engineers during an incident |
| Domain event stream | What became true | The system itself |
| Audit trail | Who is answerable | Auditors, security reviewers, customers |

You choose auditing for actions a reviewer must be able to attribute later: placing and cancelling orders, refunding payments, exporting fulfillment data, and any tenant-scoped change where a denial matters as much as a success. You declare an exemption for actions with no accountable effect, such as browsing a public storefront, and you record the rationale next to the message. Do not route audit records through the transactional outbox as your primary copy. The outbox gives at-least-once delivery to other systems, while evidence needs durability at the source. You may ship a copy to a SIEM through the outbox, but write the trail itself synchronously.

## Declare the Audit Position for Each Message

Every audited message declares the constant half of its record: the action code, the category, and the kind of target. The action code is use-case identity, not domain identity. Two call sites that raise the same domain event are two different actions when a person would describe them differently, so place an order and cancel an order carry different codes even when both change the same order aggregate.

Use the `[Audited]` attribute when the declaration is a single fact. Message assemblies reference `LiteBus.Auditing.Abstractions`, which holds the attributes, the declarations, and the record types:

```csharp
[Audited("orders.place-order", Category = "money", TargetKind = "order")]
public sealed record PlaceOrderCommand(Guid CartId) : ICommand<OrderId>;
```

Use an `IAuditDefinition<TMessage>` class when you want shared constants, compile-checked selectors, or a target read from the message itself. Attributes cannot carry delegates, so any selector needs a definition. Keep one definition class per concern, named `{Message}AuditDefinition`, separate from the authorization and idempotency definitions for the same message. When both an attribute and a definition are present, the definition wins.

The sample command below carries its target on the message, so a result selector and a scope call are both unnecessary:

```csharp
public sealed record CancelOrderCommand(Guid OrderId) : ICommand;
```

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

A message that is deliberately not audited says so, with the reason beside the message. `[AuditExempt]` is the attribute form. In a `Describe` body, the declaration helpers are `declarations.Audited(action, category, targetKind, reasonRequired)` and `declarations.NotAudited(rationale)`; `NotAudited` is that helper method, not an attribute:

```csharp
[AuditExempt("browsing a public storefront is not a sensitive action")]
public sealed record GetStorefrontQuery(Guid StoreId) : IQuery<StorefrontView>;
```

An exemption is a decision a reviewer can read, not an omission. Declaring either `[Audited]` or `[AuditExempt]` on every message makes a message with no position visible as undeclared instead of a silent gap.

## Enforce a Position on Every Message

Two composition checks and one analyzer cover different gaps, so use them together:

```csharp
builder.Services.AddLiteBus(liteBus =>
{
    liteBus.AddMessaging(messaging => messaging.RequireDeclaration<AuditDeclaration, ICommand>());
    liteBus.AddAuditing(auditing => auditing
        .ForCommands()
        .RequireUniqueActions()
        .RequireActionFormat());
});
```

| Check | Fails when | Stage |
| --- | --- | --- |
| `RequireDeclaration<AuditDeclaration, ICommand>()` | A registered command has no audit position | Composition |
| `RequireUniqueActions()` | Two messages declare the same action code | Composition |
| `RequireActionFormat()` | An action code misses the required pattern | Composition |
| Analyzer `LB1018` | A command or query declares no position in the compiled assembly | Build |

`RequireActionFormat()` applies `AuditingModuleBuilder.DefaultActionPattern` when you pass no pattern: a lowercase kebab-case category, a dot, and a lowercase kebab-case action, such as `orders.place-order`. Pass your own pattern when your existing action taxonomy uses another shape. Duplicate action codes matter because a trail cannot be queried by use case when two messages share one code, and copying a definition class is the usual way that mistake arrives.

Analyzer `LB1018` is disabled by default. Enable it in `.editorconfig` once every message in the assembly states a position:

```ini
[*.cs]
dotnet_diagnostic.LB1018.severity = warning
```

The analyzer reads `[Audited]`, `[AuditExempt]`, keyed `IAuditDefinition<TMessage>` definitions, and `Audited` and `NotAudited` calls in a `Describe` body, for definitions in the assembly being compiled. It treats a `Describe` body it cannot read as declared. The composition checks cover every shape and every assembly, so the analyzer is an earlier report for the shapes it can see, not a replacement for them.

## Supply Values Only the Handler Knows

Some parts of a record exist only while the handler runs. A command that creates an order generates the order identifier internally, and a reason composed from the caller request cannot be declared in advance. Inject `IAuditScope` into the handler and push those values:

```csharp
public sealed class PlaceOrderCommandHandler : ICommandHandler<PlaceOrderCommand, OrderId>
{
    private readonly IAuditScope _audit;

    public PlaceOrderCommandHandler(IAuditScope audit) => _audit = audit;

    public Task<OrderId> HandleAsync(PlaceOrderCommand message, CancellationToken cancellationToken = default)
    {
        var order = Order.Place(message.CartId);

        _audit.WithTarget(order.Id.ToString())
            .WithReason("customer requested")
            .WithProperty("channel", "web");

        return Task.FromResult(order.Id);
    }
}
```

`IAuditScope` carries `WithTarget`, `WithReason`, `WithProperty`, and `WithActor`. The scope holds no state of its own. It reads and writes the ambient execution context, which flows with one mediation and is discarded when that mediation ends, so two concurrent mediations never see each other. Calling a `With*` method outside a mediation raises `NoExecutionContextException`, because no record exists for the value to reach. Reading the scope outside a mediation returns null values and an empty property dictionary.

Keep properties non-identifying. A property such as a sales channel or a device class helps a review group records. A customer name or a message payload snapshot turns the audit table into a data-erasure liability, and the domain event stream already records what changed under its own retention rule.

## Read Values From the Message

When the target or the reason can be read from the message itself, declare a selector on the definition and skip the scope call in every handler. Selectors are delegates, so only a definition can carry them:

```csharp
public sealed record RefundOrderCommand(Guid OrderId, string Justification) : ICommand;

public sealed class RefundOrderCommandAuditDefinition : IAuditDefinition<RefundOrderCommand>
{
    public AuditDeclaration Audit => AuditDeclaration.Audited(
            "orders.refund-order",
            category: "money",
            targetKind: "order",
            reasonRequired: true)
        .WithTargetFrom<RefundOrderCommand>(command => command.OrderId.ToString())
        .WithReasonFrom<RefundOrderCommand>(command => command.Justification);
}
```

Pass `category`, `targetKind`, and `reasonRequired` as arguments to `Audited` so the selectors chain directly on the returned declaration. The writer consults the scope first and runs a selector only when the scope holds no value, so a handler-supplied value overrides the selector. For the reason, the pipeline decision sits between the scope and the selector: a guard denial or an answer explanation describes how the mediation ended, while the selector describes the intent, and a denied record must explain the ending. A selector result that is null or blank means the message carries no value, and `reasonRequired` still applies to the final value from either source. A selector that throws fails the record write, because a projection bug that silently produces evidence without its target or justification is worse than a failed mediation.

## Read Values From the Result

When a command creates a resource and returns its identifier or a summary as the mediation result, project the target, the reason, or extra properties from the result instead of injecting `IAuditScope` in the handler. These result selectors arrived in 8.3.0:

```csharp
public sealed class PlaceOrderCommandAuditDefinition : IAuditDefinition<PlaceOrderCommand>
{
    public AuditDeclaration Audit => AuditDeclaration.Audited(
            "orders.place-order",
            category: "money",
            targetKind: "order")
        .WithTargetFromResult<PlaceOrderCommand, CreatedOrder>((_, result) => result.OrderId.ToString())
        .WithReasonFromResult<CreatedOrder>(result => result.Note)
        .WithPropertiesFromResult<CreatedOrder>(result =>
        [
            new KeyValuePair<string, string>("currency", result.Currency)
        ]);
}
```

Each result selector has a single-type form (`<TResult>`) and a message-and-result form (`<TMessage, TResult>`). The writer runs a result selector only when the mediation ended as `Succeeded` or `Answered` and produced a non-null result of the selected type. On denied, invalid, failed, or cancelled mediations the result selectors are skipped, and message selectors still apply. Precedence matches the message selectors: `IAuditScope` wins first, the pipeline decision reason sits ahead of result and message reason selectors, a blank result value falls back to the message selector, and scope properties win over result properties on a key collision.

## Require a Reason Where the Action Demands One

Some actions are accountable only with a justification, such as an operator overriding a payment. Declare `reasonRequired: true` on the audited declaration, or set `ReasonRequired = true` on `[Audited]`. When a successful mediation reaches the record without a reason from the scope, the pipeline decision, or a selector, the writer raises `AuditReasonMissingException` instead of writing an incomplete record.

That throw happens at the observability priority, before the commit at the unit-of-work priority, so the handler work is rolled back rather than standing without its justification. Set `reasonRequired` only where that trade-off is the intent, and supply a reason on every path the handler returns through, either with `WithReason` or with a reason selector.

## Register Auditing and Choose a Destination

Auditing is one decision in one place: the auditing module from the `LiteBus.Auditing` package. You select which axes produce records, then you send those records to exactly one destination, an audit store or your own `IAuditTrail`. Configuring both fails composition, because only one of them can receive the records. Configuring auditing with no axis selected also fails composition, because no probe can report that at runtime: nothing is audited, so nothing ever fails.

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| Select an axis with `ForCommands()`, `ForQueries()`, `ForEvents()`, or `ForAllAxes()` | Required | Composition fails with no axis selected |
| Register one audit store, or call `UseTrail<T>()` | Required | Composition fails with no destination |
| Register an actor resolver with `UseActorResolver<T>()` | Optional | Records fall back to principal claims, or carry no actor |
| Add `RequireRecord()` | Optional | A failed record write leaves the mediation ending unchanged |

```csharp
builder.Services.AddLiteBus(liteBus =>
{
    liteBus.AddMessaging(_ => { });
    liteBus.AddCommands(commands => commands.RegisterFromAssembly(typeof(PlaceOrderCommand).Assembly));
    liteBus.AddQueries(queries => queries.RegisterFromAssembly(typeof(ExportOrdersQuery).Assembly));
    liteBus.AddAuditing(auditing => auditing
        .ForCommands()
        .ForQueries()
        .UseMartenStore()
        .UseActorResolver<RequestActorResolver>());
});
```

The audit stores are `UseMartenStore()`, `UsePostgreSqlStore(configure)`, `UseEntityFrameworkCoreStore<TContext>()`, `UseSqliteStore(configure)`, and `UseInMemoryStore<TDocument>()` for tests. Register one audit store per composition. Registering a second store throws `LiteBusConfigurationException`. Calling `AddAuditing` twice configures the one registered module again instead of registering a second one.

`UseTrail<T>()` lets the container build your own trail, so the trail may take dependencies of its own, and registers it as scoped by default to suit a trail that wraps a database session. Pass `InstanceLifetime.Singleton` for a trail that holds no session. `UseTrailInstance(trail)` registers a trail you already hold, as a singleton. The `litebus.audit.trail` diagnostic probe reports the lifetime it observes, because a singleton trail created around a scoped session starts without error and misbehaves under load. Capture modes and the hash chain need an audit store, so a composition that calls `UseTrail` and `UseHashChain` fails at composition.

## Capture: When the Record Reaches the Store

Capture decides when and where a record is written relative to the business commit, and the timing decides what the record may claim. Set it on the auditing builder with `Capture`, and override it for one message with an `IAuditCaptureDefinition<TMessage>` class. There is no attribute form, because an `AuditCapture` is not an attribute-compatible constant:

```csharp
public sealed class PlaceOrderCommandCaptureDefinition : IAuditCaptureDefinition<PlaceOrderCommand>
{
    public AuditCaptureDeclaration Capture => new(AuditCapture.BeforeAndOutcome());
}
```

| Variant | Behavior | What the record claims |
| --- | --- | --- |
| `AuditCapture.WithChange()` | Written in the business transaction or session | The change happened, atomically |
| `AuditCapture.AfterCommitThroughOutbox()` | Enqueued in the business transaction, delivered after commit | The change happened, eventually and reliably |
| `AuditCapture.BeforeAndOutcome()` | Intent record before the handler, outcome record at the end | The command was attempted; the outcome states the result |

`WithChange` is the default when the audit store can join the business transaction, and `WithChange(AuditLink.InTransaction)` is the variant that also updates the segment head inside that transaction. Composition picks `AfterCommitThroughOutbox` when the store cannot join the transaction, and reports the choice in the composition model instead of downgrading silently. The `BeforeAndOutcome` intent record carries `AuditOutcome.Intent` with zero duration, and a record written before commit never claims success. Denial, invalid, and failure records take the out-of-band path in every mode, because no business change exists to commit with and the record must survive the rollback. A success record from a store trail stages on the business session, so it commits or rolls back with the change. With a custom trail, staging is your trail code and your unit of work.

## Resolve the Actor

`AuditRecord.Actor` is the first column a review reads, and the one part LiteBus cannot derive. It knows the action, the outcome, the target, and the time. Who holds the request lives somewhere different in every application, so register an `IAuditActorResolver`:

```csharp
internal sealed class RequestActorResolver : IAuditActorResolver
{
    public AuditActor? Resolve(MessageCompletionContext context)
    {
        var id = context.Identity.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? context.Identity.Principal?.FindFirst("sub")?.Value;

        if (!string.IsNullOrWhiteSpace(id))
        {
            return AuditActor.User(id);
        }

        return context.Identity.HasTenant
            ? AuditActor.For("tenant", context.Identity.TenantId!)
            : AuditActor.System(context.Message.GetType().Name);
    }
}
```

The resolver runs at the completion stage, so attribution survives every path: success, denial, invalid input, failure, and cancellation. A pre-handler never runs when a guard denies, and who tried is the most useful thing a denial record can say. The context carries the message and the resolved identity as `MessageCompletionContext.Identity`, so the resolver reads the principal or the tenant from the signature instead of from ambient state. Keep the resolver free of input and output. It runs on the completion path of every audited mediation, including failures, so a database round trip there adds latency to the path that handles faults.

`AuditActor` carries a required `Id` and `Kind`, plus optional `DisplayName` and `OnBehalfOf`. `Kind` separates actions people took from actions a process took, which every review draws and an identifier alone cannot express. `Kind` is a string rather than an enumeration because the set of things that can act belongs to your application: a service account, a scanner, and a scheduled worker are all actors. `OnBehalfOf` records delegation, such as support staff acting for a customer. Returning null is legitimate when nothing established an actor. Do not invent one, because a fabricated identifier in evidence is worse than a gap a review can see. When a process acted, say so with `AuditActor.System`.

`DisplayName` is personal data, so no factory takes it. LiteBus never populates it. Set it with a line of its own only where your trail scope allows it:

```csharp
AuditActor.User(account.Id.ToString()) with { DisplayName = account.Email };
```

Without a resolver, the writer falls back to the principal on the completion identity: the `NameIdentifier` claim, then the `sub` claim, reported as `AuditActor.User` with the `Name` claim as display name. When the principal carries no usable identifier, the record keeps no actor. The fallback applies only when no resolver is registered. An explicit resolver that returns null states the attribution rule, and a principal-derived actor must not silently replace it. `IAuditScope.WithActor` overrides the resolver for the case only the handler knows, such as an actor established by exchanging a token mid-handler. Attribution that is the same for every message belongs in the resolver, because the resolver also covers the paths a handler never reaches.

## Map Outcomes, Including Refusals You Throw Yourself

The pipeline carries the distinction a security review cares about most: whether the actor was permitted. A guard that returns `Deny` reports `MediationOutcome.Denied`, and the trail records `AuditOutcome.Denied` with the guard reason. A shortcut that answers refused nobody, so it records as `Succeeded`. A validator failure records as `Invalid` and stays out of the denial list:

| Ending | `MediationOutcome` | Recorded as |
| --- | --- | --- |
| Handler ran and post-handlers completed | `Succeeded` | `Succeeded` |
| Shortcut answered without the handler | `Answered` | `Succeeded` |
| Validator reported the message malformed | `Invalid` | `Invalid` |
| Guard refused the message | `Denied` | `Denied` |
| Pipeline threw | `Failed` | `Failed` |
| Caller cancelled | `Canceled` | `Canceled` |

A fault an error handler recovered is still recorded as `Failed`, because the outcome records that a fault occurred. A message mediated through a base descriptor is audited under that descriptor declaration, so whether a mediation leaves a record never depends on scan coverage.

When your application authorizes by throwing its own exception type, LiteBus cannot classify that exception as a refusal. Register an outcome mapper to record it as a denial. Refusing through a guard or a validator needs no mapper:

```csharp
public sealed class UseCaseAuditOutcomeMapper : IAuditOutcomeMapper
{
    public AuditOutcome Map(MessageCompletionContext context) => context.Outcome switch
    {
        MediationOutcome.Failed when context.Exception is ForbiddenException => AuditOutcome.Denied,
        _ => DefaultAuditOutcomeMapper.MapByOutcome(context)
    };
}
```

Register it with `UseOutcomeMapper(new UseCaseAuditOutcomeMapper())` or `UseOutcomeMapper<UseCaseAuditOutcomeMapper>()` on the auditing builder. The mapper also decides the stable `FailureCode` on the record. A code supplied by a guard or a validator wins, a `MessageFaultException` contributes its own code, and any other failure defaults to the exception type name.

## The Record Your Trail Receives

`AuditRecord` follows the shape that NIST SP 800-53 AU-3, PCI DSS Requirement 10, and the DMTF CADF model describe: an initiator performs an action on a target, producing an outcome, observed at a time. The record is a handoff to `IAuditTrail`, not a persistence schema. What your store writes, including columns and any integrity chaining, is the store decision. Two things are deliberately absent: the message itself, and any before-and-after snapshot of the changed state. The message goes to the actor resolver instead, so a payload cannot reach audit storage by default.

| Field | Holds |
| --- | --- |
| `Id` | Time-ordered version 7 identifier, or the application-supplied id |
| `Origin` | `Mediation` from LiteBus, `Application` from your code |
| `Action` | Use-case identity, such as `orders.place-order` |
| `Actor` | Resolver or scope actor, or null |
| `Outcome` | `Succeeded`, `Denied`, `Invalid`, `Failed`, `Canceled`, or `Intent` |
| `OccurredAt`, `Duration` | When it ended, and how long mediation took |
| `Category` | Grouping for review and retention |
| `TargetKind`, `TargetId` | What was acted on |
| `Reason` | Why, where the action requires one |
| `FailureCode` | Stable code for a non-success outcome |
| `MessageType` | Message type name, for correlating with logs |
| `CorrelationId`, `TenantId` | From the execution context, when present |
| `Properties` | Non-identifying context attached by the handler |

A custom `IAuditTrail` receives one record per `WriteAsync` call, with `CancellationToken.None`, because the completion stage is not cancellable. Apply your own deadline inside the trail when the write needs one. An application that wants a different record shape passed to its trail replaces the writer with `UseRecordWriter<T>()`. The replacement owns all of record building: reading the declaration, enforcing a required reason, reading the scope, and classifying the outcome. `IAuditRecordWriter.WriteAsync(MessageCompletionContext, CancellationToken)` is the whole contract. Skipping a message with no audit position is part of that contract. Leave it out and every message on the selected axes produces a record.

## When a Record Cannot Be Written

A record write can fail when the audit store is unreachable or a mapper throws. By default the mediation ending stands: a denied command still reaches the caller as a denial, and a successful command still commits without its record. LiteBus logs the failure at error level and counts it on the `litebus.audit.write.failures` counter of the `LiteBus.Auditing` meter, with outcome and action attributes. Alert on that counter, because every count is a gap in the trail.

When an action that is not on record must not happen, add `RequireRecord()`:

```csharp
liteBus.AddAuditing(auditing => auditing
    .ForCommands()
    .UseMartenStore()
    .RequireRecord());
```

With `RequireRecord()`, a successful mediation whose record cannot be written ends as a fault with code `audit.record-not-written`, answered as HTTP 500, and the unit of work does not commit its change. A denial, failure, or cancellation changed nothing, so its record failing cannot undo anything: LiteBus logs and counts it, and the caller still receives the original ending. A replaced record writer applies its own policy.

## Audit Events and Command Batches

`ForEvents()` audits event publications with one record per publish, not one per handler. The mediation is the unit being audited, and the broadcast reports one outcome for the whole publish. Auditing both a command and the event it raises records one business change twice, once as the action somebody took and once as the fact it produced. Declare an audit position on the event when the event is evidence of something no command records, such as a fact arriving from outside the system, an inbox replay, or a scheduled reconciliation with no single commanding action behind it. An event with no audit position costs one registry lookup and writes nothing.

In a command batch, each record is buffered instead of written, and every buffered record carries the batch identifier in the `litebus.batch.id` property, so a review can group the records one batch produced. On commit, the buffered records go to the trail in command order before the single batch commit. On rollback, each buffered success is rewritten as `Failed` with failure code `litebus.batch.rolled_back`, the command that stopped the batch keeps its own outcome, and commands that never ran get no record. A trail that stages into the rolled-back transaction loses the rollback records with that transaction, so write rollback records out of band when they must survive.

Application code also writes records directly through `IAuditTrail` for events that are not the result of one mediation, such as an operator correcting data or a retention job deleting a segment. Leave `Id` unset and LiteBus assigns a version 7 identifier. Set `Id` when a retried write must find the first one, because the store holds one document per identifier and the retry overwrites instead of adding a second record. Records application code builds carry `AuditRecordOrigin.Application` by default, which a record mapper can branch on when it derives storage choices from mediation facts the direct record does not have.

## Next

- [Hash-Chained Audit Storage](audit-hash-chain.md) -- make stored records tamper-evident, checkpoint them, and verify segments.
- [The Handler Pipeline](../mediation/pipeline.md) -- the completion stage that writes the record on every path.
- [Decisions and Refusals](../mediation/decisions-and-refusals.md) -- guards, validators, and shortcuts behind the outcome mapping.
