# Cross-Cutting Policies

Cross-cutting policies are metadata a message declares about itself, such as the permission it needs and the tenant it runs in. LiteBus resolves each declaration once, when the message registry is built, and pipeline stages outside the handler read the resolved value on every dispatch. This section explains how to declare a position, how to require one, and which page covers each policy.

Prerequisites: [Core Mediation](../mediation/README.md) and [Execution Context and Identity](../mediation/execution-context.md) explain the pipeline stages and identity that read these declarations.

## Why and When to Use

A handler answers one question: what does this use case do. Authorization, tenancy, idempotency, holds, and auditing answer earlier questions about the message itself, before or after the handler runs. When those facts live in handler code, every new handler re-implements the check, and a handler that forgets the check fails silently. A declaration moves the fact beside the message, so one guard enforces it for every message that states it.

Declare a fact when a pipeline stage outside the handler needs it. Do not declare facts only the handler reads. Handler-local settings, such as defaults the handler fills in, stay in the handler. Configuration that describes one handler implementation, such as its pipeline priority, also stays with that handler. The test is deletion: remove the handler and write another one, then ask which facts about the use case survive. The surviving facts belong in a declaration.

## Declaration, Definition, and Metadata

Three words appear on every page in this section and mean different things. A declaration is the value, such as an `AuthorizationDeclaration` or a `TenancyDeclaration`. A definition is the class that states the value beside the message. Metadata is the resolved collection of values on the message descriptor, readable through `IMessageMetadataAccessor`.

LiteBus resolves metadata once at registration. A guard on the dispatch path performs a dictionary lookup by value type, not reflection over attributes. Because resolution happens at composition, a missing required position fails startup instead of failing an open guard at runtime.

## Declaring a Position

Attributes suit a single fact with a constant argument:

```csharp
[Authorized("orders.refund")]
public sealed record RefundOrder(Guid OrderId, decimal Amount, string Reason) : ICommand<Guid>;
```

Attributes stop being the right shape when the value needs real types, shared constants, or a delegate over the message. An attribute argument must be a compile-time constant, so a permission or an action code written there is a string nothing checks. A definition is ordinary C# beside the message, and the compiler checks the value against its type.

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Policies/OrderPolicyAndDurableSnippets.cs#policy-declarations-example -->
```csharp
[TenantRequired]
[Authorized("orders.refund")]
[Audited("orders.refunded", Category = "billing")]
public sealed record RefundOrder(Guid OrderId, decimal Amount, string Reason) : ICommand<Guid>;

public sealed class RefundOrderIdempotencyDefinition : IIdempotencyDefinition<RefundOrder>
{
    public IdempotencyDeclaration Idempotency =>
        IdempotencyDeclaration.KeyedBy<RefundOrder>(command => $"refund:{command.OrderId}")
            with
        { ReplayResult = true };
}

public sealed class RefundOrderHoldDefinition : IHoldDefinition<RefundOrder>
{
    public HoldDeclaration Hold =>
        HoldDeclaration.Exclusive<RefundOrder>(command => $"order:{command.OrderId}");
}
```

The snippet states three positions on one command. Tenancy and authorization come from attributes. Idempotency and the concurrency hold come from definition classes, because each value carries a delegate that reads the command. One definition class per concern keeps each decision readable in review: `RefundOrderIdempotencyDefinition` decides the key, `RefundOrderHoldDefinition` decides the hold, and neither mixes with the audit or authorization position.

### The Describe Shape

`IMessageDefinition<TMessage>` declares one or more values through a single `Describe` method:

```csharp
internal sealed class ShipOrderCommandAuditDefinition : IMessageDefinition<ShipOrderCommand>
{
    public void Describe(IMessageDeclarations declarations)
    {
        declarations.Audited("orders.ship-order", category: "lifecycle", targetKind: "order");
    }
}

internal sealed class ShipOrderCommandAuthorizationDefinition : IMessageDefinition<ShipOrderCommand>
{
    public void Describe(IMessageDeclarations declarations)
    {
        declarations.Authorized("orders.ship");
    }
}
```

`IMessageDeclarations` carries `Declare<TValue>` for any application value type, `Authorized` and `AuthorizationExempt` for the authorization position, and `Exempt<TValue>` for a recorded exemption. The Auditing package adds `Audited` and `NotAudited` extension methods for the audit position, so audit declarations use the same collection without joining the core interface. Values declared through `Describe` land in the same type-keyed metadata as values from the keyed shape, so a reader looks a value up by its own type either way.

### The Keyed Shape

`IMessageDefinition<TMessage, TValue>` contributes one value keyed by `TValue`. Named interfaces wrap the keyed shape with a readable member name, so a one-concern definition never repeats the message type and value type in an explicit implementation:

```csharp
public sealed class ShipOrderCommandPermissionDefinition : IAuthorizationDefinition<ShipOrderCommand>
{
    public AuthorizationDeclaration Authorization => AuthorizationDeclaration.Authorized("orders.ship");
}
```

LiteBus ships named definition interfaces for the built-in concerns: `IAuthorizationDefinition<TMessage>`, `IAuditDefinition<TMessage>`, `ITenancyDefinition<TMessage>`, `IIdempotencyDefinition<TMessage>`, and `IHoldDefinition<TMessage>`. Each class implements one interface and states one concern. The registry tolerates a class that implements several, and a single `Describe` body that declares two values, but committed code keeps one class per concern. Analyzer `LB1028` reports a class that implements two or more `IMessageDefinition<TMessage, TValue>` value types as an informational suggestion to split it.

A custom declaration follows the same pattern. Any interface deriving from `IMessageDefinition<TMessage, TValue>` that forwards `Value` to a better-named member works, and LiteBus applies it with no declaration-specific code:

```csharp
public sealed record RequiredPermission(string Name);

public interface IPermissionDefinition<TMessage> : IMessageDefinition<TMessage, RequiredPermission>
    where TMessage : notnull
{
    RequiredPermission Required { get; }

    RequiredPermission IMessageDefinition<TMessage, RequiredPermission>.Value => Required;
}
```

### Declaring Many Messages From One Source

`IMultiMessageDefinition` declares every message of a module from one class, for generated or centrally maintained structures:

```csharp
internal sealed class BillingDeclarations : IMultiMessageDefinition
{
    public void Describe(IMessageDeclarationCatalog catalog)
    {
        catalog
            .Describe<ChargeCardCommand>(declarations => declarations.Authorized("payments.charge"))
            .Describe<RefundPaymentCommand>(declarations => declarations.Authorized("payments.refund"));
    }
}
```

Each `Describe` receives the same `IMessageDeclarations` vocabulary as a definition class, including `Declare`, `Authorized`, `AuthorizationExempt`, `Exempt`, and the audit helpers. A source value stands where a definition value stands in precedence, and the composition model reports it as source `Source` with the source class in `SourceType`.

### Exemptions

A message that needs no declaration for a value type records an exemption with a reason, instead of staying silent:

```csharp
[DeclarationExempt(typeof(RequiredPermission), "the storefront catalogue is public, so there is no actor to authorize")]
public sealed record BrowseStorefrontQuery(Guid StoreId) : IQuery<StorefrontView>;
```

The rationale is the point. An exemption is a decision a reviewer can read, and an omission is an accident. Without the reason written down, the two look identical, which is the situation required declarations exist to end. The attribute may be applied more than once, and LiteBus aggregates every instance into one `DeclarationExemptions` value.

Built-in positions carry their own exemption spellings. `[AuthorizationExempt("reason")]` records the authorization exemption and `declarations.AuthorizationExempt("reason")` records the same halves from a definition. `[AuditExempt("reason")]` is the shorthand for an audit exemption. One exemption mechanism sits under all of them, so everything a message is exempt from reads from one place.

### Family Defaults and Conventions

A position shared by a family of messages is stated once. `DeclareDefault<TScope, TValue>` attaches a constant value to every message assignable to the scope, and `DeclareConvention<TValue>` derives a value from the message type for every message that states nothing through the earlier sources:

```csharp
registry.AddMessaging(messaging => messaging
    .DeclareDefault<IOrganizationCommand, AuthorizationDeclaration>(
        AuthorizationDeclaration.Authorized("orders.manage"))
    .RequireDeclaration<AuthorizationDeclaration, IOrganizationCommand>());
```

Sources resolve in a fixed precedence. Definitions and catalog sources win first, then attributes, then family defaults, then conventions. A declaration applies to the message type it names and to every message assignable to it, and the more derived declaration wins when two cover one message. Two definitions declaring the same value type for the same message, or two equally specific declarations from unrelated interfaces, fail composition instead of resolving by scan order. A definition must expose a parameterless constructor, because LiteBus instantiates it once during registration.

Defaults and conventions differ in one respect that matters. A default participates in conflict detection: repeating it with a different value fails composition naming both sources. A convention is a function of the message type with no equality, so one value type carries one convention and returning `null` states that the convention does not apply. Use a default when every message in the scope shares one value. Use a convention when the value varies by type, such as an audit action derived from the type name.

## Requiring a Position

A declaration protects the messages that state it. A command that forgets its position looks exactly like a command that needs none, so an unguarded use case passes where a considered one is refused. `RequireDeclaration` closes that gap at composition:

```csharp
registry.AddMessaging(messaging => messaging
    .RequireDeclaration<AuthorizationDeclaration, ICommand>()
    .RequireDeclaration<TenancyDeclaration>());
```

Three overloads cover three scopes. The parameterless overload requires a position from every registered message. The two-type overload requires it from every message assignable to the scope type. The predicate overload takes a selection function plus a description in the words the error uses, for a rule no marker type captures. Prefer a marker type over a namespace string: a namespace rename can move messages out of a string-keyed scope without any error, and an authorization or tenancy requirement that stops applying leaves commands unguarded.

Every overload takes a `DeclarationEnforcement` parameter, `Fail` by default. `Fail` ends composition with a `MessageDeclarationException` naming every offending message, grouped by the omitted declaration and the scope of the requirement. `Report` lets composition succeed and lists offenders through the `litebus.declarations` diagnostic probe, which reports `Degraded` until every message in scope states a position and `Healthy` after that. Report mode suits a family adopting positions message by message; switch the requirement to `Fail` once the probe reports healthy.

Analyzers enforce the same rule at compile time. The relevant diagnostics are:

| Diagnostic | Reports | Default |
| --- | --- | --- |
| `LB1018` | A handled command or query with no audit position | Warning, disabled |
| `LB1020` | A handled command or query with no position on a configured value type | Warning, disabled |
| `LB1021` | A configured required declaration type that does not resolve | Warning, enabled |
| `LB1028` | A definition class that mixes two or more concerns | Info, enabled |

`LB1020` reads its value types from `litebus_required_declarations` in `.editorconfig` and reports the omission on the message while you write it. `LB1018` is the preconfigured case for `AuditDeclaration`. Composition checks cover what the analyzer cannot see: defaults, conventions, events, and messages registered from an assembly outside the compilation. Keep both mechanisms on any position you require.

## Reading Metadata

Resolve `IMessageMetadataAccessor` from the container to read declarations from application code:

```csharp
var found = accessor.TryGet<RefundOrder, AuthorizationDeclaration>(out var authorization);
var audited = accessor.ForMessage(typeof(RefundOrder)).Contains<AuditDeclaration>();
```

Because metadata resolves once at registration, a read costs a dictionary lookup. A type the registry does not hold raises `MessageMetadataNotFoundException` instead of answering with an empty collection, so a missing registration cannot read as a passing permission check. An unregistered runtime type that mediation resolves through a base descriptor reads that descriptor metadata.

## Registering Policies

Declarations state positions. Registration decides which guards enforce them and which policies answer the declared names. The policies in this section register on the messaging builder, alongside the requirements:

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Policies/OrderPolicyAndDurableSnippets.cs#policy-registration-example -->
```csharp
public static class OrderPolicyRegistration
{
    public static void ConfigurePolicies(ILiteBusBuilder liteBus)
    {
        liteBus.AddMessaging(messaging =>
        {
            messaging.UseTenancy();
            messaging.UseHolds();
            messaging.AddAuthorizationPolicies(policies =>
            {
                policies.Add(
                    "orders.refund",
                    MessagePolicy.All(
                        MessagePolicy.SignedIn(),
                        MessagePolicy.Permission("orders:refund"),
                        MessagePolicy.RecentSignIn(TimeSpan.FromMinutes(15))));
            });
        });

        liteBus.AddAuditing(auditing => auditing
            .Capture(AuditCapture.WithChange())
            .UseHashChain(chain => chain.CheckpointWhen(CheckpointPolicies.EveryRecords(100))));
    }
}
```

Every registration in LiteBus follows one conflict rule. An identical repeat is a no-op. A conflicting repeat fails composition naming both sources. A deliberate override calls `Replace`. The rule covers declarations, defaults, contracts, policies, and refusal mappings alike, so a composition assembled from several helpers repeats registrations without effect until two of them disagree.

## The Policies in This Section

| Page | Question it answers | Start here when |
| --- | --- | --- |
| [Authorization](authorization.md) | May this caller send this message | A use case names who may act |
| [Tenancy](tenancy.md) | Which tenant does this message run in | Work is scoped per customer |
| [Command Idempotency](idempotency.md) | Has this command already run | A retry must not double-charge |
| [Concurrency Holds](holds.md) | Is another operation in flight on this aggregate | Two commands must not overlap |
| [Auditing](auditing.md) | What must the record of this action contain | An action needs a durable trail |
| [Hash-Chained Audit Storage](audit-hash-chain.md) | How is the audit trail kept tamper-evident | Records need checkpointed continuity |
| [Recurring Commands](recurring-commands.md) | When does this command run without a caller | Work follows a schedule |
| [Projections](projections.md) | How does an event update a read model | A read side consumes events |

## Next

- [Authorization](authorization.md): declare who may send a message and register the policies that decide it.
- [Tenancy](tenancy.md): declare whether a message requires a tenant, runs across tenants, or belongs to none.
- [Roslyn Analyzers](../reference/analyzers.md): configure `LB1018`, `LB1020`, `LB1021`, and `LB1028` for your required declarations.
- [The Handler Pipeline](../mediation/pipeline.md): see the stages that read this metadata before and after the handler.
