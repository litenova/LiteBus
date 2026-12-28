# Authorization

Authorization decides whether the caller behind a message may proceed, before the handler runs anything. A message declares the policy it requires, and a guard evaluates that policy against the mediation identity. This page covers the declaration shapes, the built-in policy checks, the ports a composition supplies, and the line between a caller refusal and an operator fault.

Prerequisites: [Cross-Cutting Policies](README.md) explains declarations and required positions, and [Execution Context and Identity](../mediation/execution-context.md) explains the identity the checks read.

## Why and When to Use

Authorization belongs before the handler, because a handler that starts work for an unauthorized caller has usually already read or changed state by the time the check inside it runs. Declaring the requirement beside the message lets one guard enforce it for every command, query, and event, and lets a review list the policies a codebase depends on without opening every handler.

Declare a position on every message a caller can send. Skip the declaration only where a category rule covers the message, such as events, which publish facts rather than requests. Do not use a policy check for a rule the handler must evaluate against state it loads itself, such as whether a refund amount exceeds the remaining payment balance. That rule reads domain data the policy context does not carry, so it stays in the handler or in a condition that loads the state.

## Stating the Position

A message carries one authorization position: either the name of a policy the caller must satisfy, or an exemption with a reason. Four shapes state the same position, and LiteBus resolves all four into one `AuthorizationDeclaration` on the message metadata.

Use an attribute when the position is a single fact:

```csharp
[Authorized("orders.refund")]
public sealed record RefundOrder(Guid OrderId, decimal Amount, string Reason) : ICommand<Guid>;

[AuthorizationExempt("browsing the storefront catalogue is public, so there is no actor to authorize")]
public sealed record BrowseStorefrontQuery(Guid StoreId) : IQuery<StorefrontView>;
```

Use a keyed definition when the policy name should come from shared constants a rename can find:

```csharp
public sealed class RefundOrderAuthorizationDefinition : IAuthorizationDefinition<RefundOrder>
{
    public AuthorizationDeclaration Authorization =>
        AuthorizationDeclaration.Authorized(Policies.Orders.Refund);
}
```

Use `Describe` when the message declares more than one value and one definition states them all:

```csharp
internal sealed class ShipOrderCommandDefinition : IMessageDefinition<ShipOrderCommand>
{
    public void Describe(IMessageDeclarations declarations)
    {
        declarations.Authorized("orders.ship");
        declarations.Audited("orders.ship-order", category: "lifecycle", targetKind: "order");
    }
}
```

An exemption in `Describe` form records both halves, exactly as `[AuthorizationExempt]` does: the declaration a guard reads and the exemption a requirement reads.

```csharp
declarations.AuthorizationExempt("the liveness probe has no actor to authorize");
```

When an attribute and a definition declare the same message, the definition wins, because both contribute the same value type and the definition is applied later. The declaration states what the message requires. It authorizes nothing by itself, because a guard evaluates it.

Events publish with no declaration. The event module declares a default exemption for the `IEvent` scope, so publishing an event, including an event replayed from durable storage, asks nothing of the caller. An explicit per-event declaration still applies where an event needs a position, because a declaration written closer to the message overrides the family default.

### Requiring a Position

A declaration works only when every message states one. A command that forgets its position looks exactly like a command that needs no authorization, so a guard that allows undeclared messages turns the omission into an unguarded use case. Require the position at composition, scoped to the messages the rule covers:

```csharp
registry.AddMessaging(messaging => messaging
    .RequireDeclaration<AuthorizationDeclaration, ICommand>()
    .RequireDeclaration<AuthorizationDeclaration, IQuery>());
```

Composition then fails with an error naming every command or query that declares nothing and records no exemption. Scope the requirement on a type rather than a namespace, because a namespace rename can move messages out of a string-keyed scope with no error. At compile time, configure `LB1020` with `LiteBus.Messaging.Abstractions.AuthorizationDeclaration` as a required declaration type. Keep both: the analyzer reports the omission on the message while you write it, and the composition check covers messages registered from an assembly the analyzer never saw.

## Registering Policies

`AddAuthorizationPolicies` on the messaging builder registers named policies, contributed conditions, and the ports the checks read. Each message selects its policy by the name it declares, and policy names compare ordinally, so two names that differ only by case are two policies.

```csharp
registry.AddMessaging(messaging => messaging.AddAuthorizationPolicies(policies => policies
    .Add("orders.refund", MessagePolicy.All(
        MessagePolicy.SignedIn(),
        MessagePolicy.Permission("orders.refund"),
        MessagePolicy.RecentSignIn(TimeSpan.FromMinutes(15))))
    .Add("orders.ship", MessagePolicy.All(
        MessagePolicy.SignedIn(),
        MessagePolicy.Tenant(),
        MessagePolicy.Permission("orders.ship")))));
```

Each name carries one policy. An identical repeat is a no-op, because policies are records that compare by value. A conflicting repeat fails composition naming the policy name and both policies, and `Replace` overwrites deliberately. The call is additive across assemblies: each module in a modular monolith contributes its own `AddAuthorizationPolicies` call to the same set, while the guard and the composition check register once, on the first call.

A composition that uses `AddAuthorizationPolicies` also fails at startup when a message declares a policy name no call registered. The error names every unknown name and the messages that use it, so a typo fails once where it was written instead of denying every request. Without the call, an unknown name that reaches mediation is a configuration fault: the guard raises `MessageFaultException` carrying the `authorization.unknown-policy` code.

Setting up authorization takes up to three registrations, and each one fails differently when omitted:

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| Declare a position on each caller-sent message | Required | `RequireDeclaration` fails composition, or the guard denies with `declaration.missing` |
| Register each declared policy name with `Add` | Required | Composition fails naming the unknown policy, or mediation faults with `authorization.unknown-policy` |
| Register an `IPermissionLookup` when a policy uses `Permission` | Required with `Permission` | The policy faults with `authorization.permission-lookup-missing` on every evaluation |

## How a Policy Evaluates

Every check reads one `AuthorizationContext`, built once per guard decision. It carries the message and its runtime type, the mediation identity as `Identity` (the calling principal and the tenant), the dispatch scope as `Services`, the mediation clock as `Clock`, the instant the mediation started as `HandledAt`, and the mediation execution context as `ExecutionContext`. `Services` is the mediation dispatch scope, not the application root, so a port resolved from it observes the same scoped services the handlers do. Every contributed condition and the named policy observe the same instance.

One authorized message runs one fixed order: every registered condition in registration order, then the policy registered under the declared name. The first denial wins, and a fault ends the evaluation as a fault. An exempt message allows in the base guard and never reaches the policies. A message declaring nothing denies with the `declaration.missing` code, because a use case nobody considered must not pass a check nobody wrote for it.

The authorization guard runs before the tenancy guard, with stable priorities across releases. A signed-out caller on a tenant route therefore receives the authorization refusal before the tenancy refusal. An application that checks the tenant before a permission puts `Tenant()` inside its policy, as in `All(SignedIn(), Tenant(), Permission("orders.ship"))`, instead of reordering the guards.

## The Built-In Checks

Each check is a static factory on the abstract `MessagePolicy` record. A check the factories cannot express is a record subclass that overrides `EvaluateAsync` with an explicit constructor, because only records may inherit from a record. The guard treats a custom policy exactly like a built one, so the composition vocabulary and the evaluation order stay in one place.

| Check | Allows when | Denial code |
| --- | --- | --- |
| `SignedIn()` | The identity carries an authenticated principal | `authorization.not-signed-in` |
| `Tenant()` | The identity carries a well-formed tenant | `tenancy.required` or `tenancy.invalid` |
| `Permission("orders.refund")` | The lookup grants the permission | `authorization.missing-permission` |
| `Claim("department", "payments")` | The principal carries the claim and value | `authorization.forbidden` |
| `RecentSignIn(window)` | The last sign-in is inside the window | `authorization.forbidden` |
| `System()` | The identity declares system work with `IsSystem` | `authorization.forbidden` |
| `Self<ApproveRefundCommand>(command => command.ApproverId.ToString())` | The caller is the subject the message names | `authorization.forbidden` |
| `SentBy<PlaceOrderCommand>()` | The enclosing mediation handles the named message | `authorization.not-sent-by` |

`SignedIn()` requires an authenticated principal, not an object present on the identity. An anonymous request still carries a principal with an unauthenticated identity, and presence alone does not count as signed in. A denial carries `authorization.not-signed-in`, so an HTTP boundary answers it with an authentication challenge rather than a refusal.

`Tenant()` allows when the mediation identity carries a tenant, and denies with `tenancy.required` when it carries none. When an `ITenantIdentifierValidator` is registered, a malformed tenant denies with `tenancy.invalid`; with none registered, any non-blank tenant passes. Ordering `All(SignedIn(), Tenant(), Permission(...))` asks a signed-out caller to authenticate before a tenant-less caller is refused.

`Permission(permission)` reads the grant through the registered `IPermissionLookup`. LiteBus carries the permission name from the policy to the lookup and never interprets it: whether `orders.refund` is a role, a scope, or a row in a permissions table stays in the application. With no lookup registered, the check faults instead of guessing, as described under [Refusal or Fault](#refusal-or-fault).

`Claim(type, value)` allows when the principal carries a claim of the given type and, when a value is passed, that value. A call with no value is the presence check. A caller that is not signed in denies with `authorization.not-signed-in`; a signed-in caller without the claim denies with `authorization.forbidden`. Type and value compare ordinally.

`System()` allows a system run and denies any other call. A system run is a mediation whose identity declares `IsSystem`, such as `ExecutionIdentity.System`, a background reaction, or a recurring job the library starts itself. An anonymous call denies, and any call carrying a principal denies. System work inside a tenant combines both facts on one identity:

```csharp
var settings = new CommandMediationSettings
{
    Identity = ExecutionIdentity.System with { TenantId = "tenant-a" }
};
```

`Self<TMessage>(subjectId)` allows when the caller is the subject the message names, as in `Self<ApproveRefundCommand>(command => command.ApproverId.ToString())` for a command that names its approver. The principal identifier is its `ClaimTypes.NameIdentifier` claim, else its `sub` claim, and the identifiers compare ordinally. A caller that is not signed in denies with `authorization.not-signed-in`. Ownership that cannot be confirmed refuses: a message of another type, a message naming no subject, a principal carrying no identifier, and a mismatched identifier all deny with `authorization.forbidden`. Another signed-in employee cannot approve the same refund through a guessed identifier, because only the named approver passes.

`SentBy<TParent>()` allows when the enclosing mediation handles a message assignable to `TParent`, read from the parent execution context. A root mediation denies with `authorization.not-sent-by`. It admits a named caller without granting it the permission, as in `Any(Permission("orders.export"), SentBy<ExportOrdersQuery>())`.

### Recent Sign-In

`RecentSignIn` allows when the last sign-in is recent, which gates sensitive actions such as releasing a payment or refunding an order. The constant overloads hold a fixed window:

```csharp
MessagePolicy.RecentSignIn(TimeSpan.FromMinutes(15))
MessagePolicy.RecentSignIn(TimeSpan.FromMinutes(15), "session_start")
```

The sign-in instant comes from the registered `ISignInInstantSource` when one is present, else from the `auth_time` claim in Unix seconds, or from the claim type the two-argument overload names. A caller that is not signed in denies with `authorization.not-signed-in`. A signed-in caller whose sign-in is older than the window denies with `authorization.forbidden`. A signed-in caller with a missing or unparsable sign-in instant faults with `authorization.sign-in-instant-unknown`, because the age cannot be confirmed.

The window is a business setting, so it can resolve per evaluation. Pass an `IRecentSignInWindow` instance, or name the type with `RecentSignIn<TWindow>()` to resolve it from the dispatch scope on every evaluation. One policy then serves a tenant with a five-minute window and another with fifteen, and a changed setting applies with no composition rebuild. A signed-out caller denies before the window resolves, so no port is read for a caller already refused. When the named window type is not registered, the policy faults with `authorization.recent-sign-in-window-missing` rather than guessing.

## Combining Checks

`All(params MessagePolicy[])` allows when every inner policy allows, evaluated in order. The first result that is not an allow wins and evaluation stops there, so a later policy never overrides an earlier refusal. An empty conjunction allows.

`Any(params MessagePolicy[])` allows when any inner policy allows, evaluated in order. The first allow wins. When nothing allows, the first fault is returned ahead of any denial, and otherwise the first denial is returned, so the refusal names the earliest requirement the caller missed. An empty disjunction denies with `authorization.forbidden`.

`When(condition, inner)` applies an inner policy only when the condition holds for the evaluation context. When the condition does not hold, the policy allows without evaluating the inner policy, because a rule that does not apply must not refuse.

`Public()` always allows, as the permanent policy for public routes such as sign-in start, where there is no caller to authorize yet. `Allow()` also always allows, as the branch of a `When` that needs no check and as the placeholder a composition holds until the real rule is written. Use `Public()` where the message is public by design, so a reviewer does not read it as an unfinished rule. `Deny(reason)` always denies with `authorization.forbidden`, stating in the composition's own words what to do instead.

`WithRefusal(code, reason)` wraps a policy so a denial carries the given code and, when a reason is passed, the given reason. An allow passes through unchanged, and so does a fault. The three-argument overload rewrites only a denial carrying one inner code:

```csharp
policies.Add("orders.refund", MessagePolicy.All(
    MessagePolicy.SignedIn(),
    MessagePolicy.Permission("orders.refund"))
    .WithRefusal("orders.refund-denied", "refunding this order needs the payments role"));
```

## Refusal or Fault

Policies evaluate to one of three results: allow, deny with a stable code and a human reason, or fault with a code, a reason, and a cause. A denial is an expected, caller-actionable end. A fault is a configuration or dependency failure an operator must fix. The guard maps an allow to an allow verdict, a denial to a refusal carrying the same code and reason, and a fault to `MessageFaultException`. The mediation then ends as `MediationOutcome.Failed`, the fault is logged, and transports answer it as a server error. Combinators pass a fault through unchanged: `All` propagates it past a later allow, `Any` returns it when no branch was decidable, `When` never erases one, and `WithRefusal` rewrites denials only. A fault is never a refusal, and an application refusal code never masks one.

The distinction decides the response to each failure:

| Situation | Kind | Code |
| --- | --- | --- |
| Caller does not hold the permission | Denial, HTTP 403 | `authorization.missing-permission` |
| Caller is not signed in | Denial, HTTP 401 | `authorization.not-signed-in` |
| No `IPermissionLookup` registered for a `Permission` check | Fault, HTTP 500 | `authorization.permission-lookup-missing` |
| Declared policy name registered nowhere | Fault, HTTP 500 | `authorization.unknown-policy` |
| Sign-in instant missing or unparsable | Fault, HTTP 500 | `authorization.sign-in-instant-unknown` |

Registering the permission lookup is the common missing step. A composition that declares `Permission("orders.refund")` policies and registers no lookup faults on the first evaluation instead of denying, because guessing at a grant would admit callers the composition meant to refuse. Register one implementation when a composition uses `Permission`:

```csharp
public sealed class RolePermissionLookup : IPermissionLookup
{
    public ValueTask<bool> HasPermissionAsync(
        ExecutionIdentity identity,
        string permission,
        AuthorizationContext context,
        CancellationToken cancellationToken)
    {
        return new ValueTask<bool>(identity.Principal?.IsInRole(permission) == true);
    }
}
```

Register it on the policy builder with `UsePermissionLookup<RolePermissionLookup>()`. Only one lookup serves a composition, so a second call naming another type fails composition, while repeating the same type is harmless.

## Ports the Composition Supplies

`IPermissionLookup` decides whether an identity holds a permission, as above. `ISignInInstantSource` supplies the sign-in instant when it lives outside the token claims, such as in a server-side session record:

```csharp
public interface ISignInInstantSource
{
    ValueTask<DateTimeOffset?> GetSignInInstantAsync(
        AuthorizationContext context,
        CancellationToken cancellationToken);
}
```

Register one with `UseSignInInstantSource<TSource>()` under the same one-source rule as the permission lookup. With none registered, a recent sign-in policy reads the `auth_time` claim.

`IRecentSignInWindow` resolves the window per evaluation from the evaluation context, so the tenant comes from `context.Identity.TenantId` and settings resolve from `context.Services`:

```csharp
public sealed class TenantSignInWindow : IRecentSignInWindow
{
    public ValueTask<TimeSpan> GetWindowAsync(
        AuthorizationContext context,
        CancellationToken cancellationToken)
    {
        return new ValueTask<TimeSpan>(context.Identity.TenantId == "payments-intensive"
            ? TimeSpan.FromMinutes(5)
            : TimeSpan.FromMinutes(30));
    }
}
```

## Conditions a Feature Contributes

An `IAuthorizationCondition` is a check one feature contributes that runs for every authorized message before the named policy:

```csharp
public interface IAuthorizationCondition
{
    ValueTask<PolicyResult> EvaluateAsync(AuthorizationContext context, CancellationToken cancellationToken);
}
```

Conditions run in registration order and the first deny wins, so register the cheapest, most general condition first. A condition observes the same `AuthorizationContext` the named policy does, and it must stay free of effects a caller would not want from a may-I question, because the guard stage also runs when the pipeline evaluates a message without performing it. A condition that cannot decide, such as one reading a port nobody registered, reports a fault, which ends the mediation as failed rather than as a refusal.

```csharp
public sealed class FulfilmentFreezeCondition : IAuthorizationCondition
{
    public ValueTask<PolicyResult> EvaluateAsync(AuthorizationContext context, CancellationToken cancellationToken)
    {
        var frozen = context.MessageType == typeof(ShipOrderCommand)
            && context.Services.GetService(typeof(IFulfilmentFreezeSwitch)) is IFulfilmentFreezeSwitch pendingSwitch
            && pendingSwitch.IsFrozen;

        return new ValueTask<PolicyResult>(frozen
            ? PolicyResult.Deny("fulfilment.frozen", "shipping is paused while the warehouse count finishes")
            : PolicyResult.Allow);
    }
}
```

Register a global condition with `AddCondition<TCondition>()`. Use `Condition<TCondition>()` inside a policy plus `RegisterCondition<TCondition>()` on the builder for a rule one policy owns, so messages that never name it never pay for it. When a policy names a condition type the dispatch scope did not register, the policy faults with `authorization.condition-missing` rather than guessing.

## Writing Your Own Guard

When a rule needs application state no shared check can express, derive a guard from `AuthorizationGuard<TMessage>` and implement only the check. The base guard reads the declaration for the runtime message type, allows exempt messages, and calls `AuthorizeAsync` with the declared policy on everything else. `CurrentIdentity` on the base class exposes the mediation identity, and `ExecutionIdentity.Anonymous` outside a mediation.

```csharp
public sealed class OrderAuthorizationGuard<TCommand> : AuthorizationGuard<TCommand>
    where TCommand : ICommand
{
    private readonly IAccessAuthorizer _authorizer;

    public OrderAuthorizationGuard(IMessageMetadataAccessor metadata, IAccessAuthorizer authorizer)
        : base(metadata)
    {
        _authorizer = authorizer;
    }

    protected override async Task<Verdict> AuthorizeAsync(string policy, TCommand message, CancellationToken cancellationToken)
    {
        return await _authorizer.HoldsAsync(policy, cancellationToken).ConfigureAwait(false)
            ? Verdict.Allow
            : Verdict.Deny($"the caller is not authorized under {policy}");
    }
}
```

Register the subclass once as an open generic, and it covers every command:

```csharp
registry.AddCommands(builder => builder.Register(typeof(OrderAuthorizationGuard<>)));
```

A message declaring nothing denies with the `declaration.missing` code. Override `DecideUndeclaredAsync` to allow undeclared messages while a declaration rollout is in progress, and pair the guard with `RequireDeclaration` so the override becomes unreachable once every message states its position. A composition that calls `AddAuthorizationPolicies` gets the built-in policy guard for its declared policies, and fails at startup for a declared policy name no call registered.

A check the combinators cannot express can also be a `MessagePolicy` record subclass. Override `EvaluateAsync(AuthorizationContext, CancellationToken)` and return `PolicyResult.Allow`, `PolicyResult.Deny(code, reason)`, or `PolicyResult.Fault(code, reason, cause)`. Name the result type where the subclass wraps it, as in `new ValueTask<PolicyResult>(...)`, because the factories return derived result types.

## Commands That Reactions Send

A reaction runs as a principal-less system identity in the envelope tenant, with the tenant restored and no principal persisted. A caller-only policy such as `All(SignedIn(), Permission("orders.refund"), Tenant())` refuses every reaction send, and the refusal surfaces as a failed durable delivery. Compose the caller branch and the system branch explicitly for commands that both callers and reactions send:

```csharp
policies.Add("orders.refund", MessagePolicy.All(
    MessagePolicy.Any(
        MessagePolicy.All(
            MessagePolicy.SignedIn(),
            MessagePolicy.Permission("orders.refund")),
        MessagePolicy.System()),
    MessagePolicy.Tenant()));
```

A signed-in caller with the permission passes the first branch, a reaction passes the second, and both still need the tenant. Keep `System()` out of policies for commands reactions never send, so a system run cannot reach a caller-only use case.

## Decision Points

`MessagePolicy.Decide<TDecisionPoint>(action, resourceKind, resourceId)` answers through an `IAuthorizationDecisionPoint` resolved from the dispatch scope on every evaluation. Use it when the decision needs a relationship or attribute engine rather than a permission string: the decision point returns allow, deny, or fault, and the policy answers whatever it returns. When the decision point type is not registered, the policy faults with `authorization.decision-point-missing` rather than guessing.

## Next

- [Tenancy](tenancy.md): declare whether a message requires a tenant, runs across tenants, or belongs to none.
- [Decisions and Refusals](../mediation/decisions-and-refusals.md): see how a denial reaches the caller and how `TrySendAsync` reports it.
- [Execution Context and Identity](../mediation/execution-context.md): see how the mediation identity resolves before any guard runs.
- [Cross-Cutting Policies](README.md): revisit declarations, exemptions, and required positions.
