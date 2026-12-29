# Tenancy

Tenancy states whether a message runs inside one tenant, across tenants, or with no tenant at all. A declaration beside the message states the position, one guard enforces it against the mediation identity, and the tenant then travels onto durable envelopes, idempotency keys, saga correlations, and audit records. This page covers the three positions, the guard, tenant validation, and each path the tenant takes after the guard allows the message.

Prerequisites: [Cross-Cutting Policies](README.md) explains declarations and required positions, and [Execution Context and Identity](../mediation/execution-context.md) explains where the tenant on the identity comes from.

## Why and When to Use

A missing tenant check is a data leak between customers: a handler that runs without a tenant reads and writes rows across every customer boundary at once. Stating the position beside the message makes the scoping decision reviewable. The tenant-required messages are visible in one place, and the messages that deliberately run across tenants carry the reason in the declaration.

Declare a position on every message in a multi-tenant application. Use `TenantRequired` for the normal case, where the work belongs to one customer. Use `CrossTenant` for work that legitimately spans customers, such as a retention purge, and `NoTenant` for work that happens before a tenant exists, such as sign-in. Skip tenancy entirely in a single-tenant application, where no message declares a position and no guard runs.

## Stating the Position

Every message in a multi-tenant application is in one of three positions:

```csharp
[TenantRequired]
public sealed record RefundOrder(Guid OrderId, decimal Amount, string Reason) : ICommand<Guid>;

[CrossTenant("the retention job purges expired orders across every tenant")]
public sealed record PurgeExpiredOrdersCommand(DateOnly Before) : ICommand;

[NoTenant("sign-in creates the session, so there is no tenant yet")]
public sealed record SignInCommand(string Email, string Password) : ICommand<SessionToken>;
```

A cross-tenant or tenantless position is a decision, not an omission. The rationale sits beside the message, so a reviewer sees which messages run outside one tenant and why. It also lets a requirement distinguish a considered position from a message nobody looked at.

Use a definition class when the position should come from shared types, or when the message already carries definition classes for other concerns. One definition class states one concern, so the tenancy definition sits beside the authorization and audit definitions for the same message:

```csharp
internal sealed class RefundOrderTenancyDefinition : ITenancyDefinition<RefundOrder>
{
    public TenancyDeclaration Tenancy => TenancyDeclaration.Required();
}
```

A position is a `TenancyDeclaration`, built with `TenancyDeclaration.Required()`, `TenancyDeclaration.CrossTenant(reason)`, or `TenancyDeclaration.None(reason)`. The three positions are separate types, `TenantRequiredDeclaration`, `CrossTenantDeclaration`, and `NoTenantDeclaration`, so a declaration cannot hold an invalid combination of positions. When an attribute and a definition declare the same message, the definition wins, because both contribute the same value type and the definition is applied later.

## Requiring a Position and Registering the Guard

`UseTenancy()` on the messaging builder registers `TenancyGuard<TMessage>` once as an open generic, so one call covers every message. Register the guard and the requirement in the same call:

```csharp
registry.AddMessaging(messaging => messaging
    .UseTenancy()
    .RequireDeclaration<TenancyDeclaration>());
```

The guard alone allows a message that declares nothing, so an application can adopt tenancy declaration by declaration. The requirement removes that allowance: composition fails with an error naming every registered message without a position, whatever shape declared it and whichever assembly holds the definition. Scope the requirement when the rule covers part of the registry, such as `RequireDeclaration<TenancyDeclaration, ICommand>()` for commands only. Scope on a type rather than a namespace, because a namespace rename can move messages out of a string-keyed scope with no error, and for tenancy that failure leaves a command unscoped.

Setting up tenancy takes two registrations, and each fails differently when omitted:

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| Call `UseTenancy()` to register the guard | Required | No guard runs, and tenant-required messages pass with no tenant |
| Declare a position on each message, or call `RequireDeclaration<TenancyDeclaration>()` | Required together | Undeclared messages pass the guard as unscoped work |
| Register a tenant validator with `ValidateTenant` | Optional | Any non-blank tenant passes, including malformed identifiers |

## How the Guard Decides

The guard reads the declaration for the runtime message type and checks it against `ExecutionIdentity.TenantId` on the mediation identity. A `TenantRequired` message is denied with the `tenancy.required` code when the identity has no tenant. When a validator is registered and rejects the tenant, the denial carries `tenancy.invalid` instead. A `CrossTenant` or `NoTenant` message allows, because it already stated that it runs outside one tenant, and the guard does not validate an ambient tenant for those positions.

A denied message is refused before the handler runs, and the denial is recorded like any other mediation outcome. An HTTP boundary answers `tenancy.required` with `403 Forbidden` and `tenancy.invalid` as an invalid request, because the tenant value itself cannot be used.

The guard denies with the single `tenancy.required` code whether the caller is anonymous or signed in without a tenant. The identity alone cannot tell the two apart. Keep the single code and split the cases with a sign-in check first: the authorization guard or the endpoint answers a principal-less caller with its own sign-in code and status, and only a signed-in caller without a tenant reaches the tenancy denial.

The authorization guard runs before the tenancy guard, with stable priorities across releases. A signed-out caller on a tenant route therefore receives the authorization refusal before the tenancy refusal. An application that checks the tenant before a permission puts `Tenant()` inside its authorization policy instead of reordering the guards.

Composition requires the declaration, but nothing checks that every dispatch path can supply a tenant. A tenant-required message dispatched from a path with no ambient identity, such as a worker or a recurring factory that builds a bare command, fails at runtime when that path runs. Pass an explicit identity on those paths so the tenant is present before the guard runs:

```csharp
var settings = new CommandMediationSettings
{
    Identity = ExecutionIdentity.ForTenant("tenant-a")
};
```

## Validating Tenant Identifiers

By default, `Tenant()` and the tenancy guard accept any non-blank tenant. When tenant identifiers follow a stricter shape, such as workspace identifiers, a malformed claim would otherwise pass the guard and fail later in a handler. Register the shape once on the tenancy options, and the guard, the `Tenant()` policy, and tenant sources all consult it:

```csharp
registry.AddMessaging(messaging => messaging
    .UseTenancy(tenancy => tenancy
        .ValidateTenant(tenantId => Guid.TryParse(tenantId, out _)))
    .RequireDeclaration<TenancyDeclaration>());
```

Three overloads cover three lifetimes. `ValidateTenant(Func<string, bool>)` takes a predicate that runs for every mediation carrying a tenant, so it must be thread-safe and free of side effects. `ValidateTenant<TValidator>()` takes a validator type constructed from the dispatch scope, for validation that needs services such as a tenant record lookup. `ValidateTenantInstance(ITenantIdentifierValidator)` takes a pre-created validator shared for the life of the process, which cannot observe scoped dependencies. One validator serves a composition: repeating the same registration is a no-op, and configuring a different one fails composition naming both.

## Where the Tenant Comes From

The guard checks `TenantId` on the mediation identity, resolved in this order: the identity passed on the mediation settings, the identity of the enclosing mediation when mediations nest, the identity a durable dispatcher restores from the envelope (tenant only, because a principal is never persisted), the registered `IExecutionIdentityProvider`, and finally `ExecutionIdentity.Anonymous`. The ASP.NET Core integration registers a provider that reads the principal and the tenant from the current request, so an HTTP caller carries its tenant into mediation with no handler code.

`ExecutionIdentity.ForTenant(tenantId)` builds a tenant-only identity, and a blank tenant maps to `Anonymous`. `ExecutionIdentity.For(principal, tenantId)` builds an identity from a principal and an optional tenant. System work inside one tenant combines `IsSystem` with a tenant on one identity, as in `ExecutionIdentity.System with { TenantId = "tenant-a" }`, which passes a `System()` authorization policy and the tenancy guard together.

## How the Tenant Propagates

The tenant on the mediation identity travels to each durable surface the work touches. Each path below reads the ambient tenant, so call sites do not repeat it.

### Inbox and Outbox Envelopes

`UseAmbientTenant()` on the outbox and inbox builders stamps the tenant of the ambient execution identity onto envelopes whose items carry no explicit tenant:

```csharp
builder.AddOutbox(outbox =>
{
    outbox.UseAmbientTrace();
    outbox.UseAmbientTenant();
});

builder.AddInbox(inbox =>
{
    inbox.UseAmbientTrace();
    inbox.UseAmbientTenant();
});
```

Precedence is fixed. An explicit tenant on the item always wins. When the item is unscoped and the option is enabled, the envelope factory stamps the ambient tenant. Outside a mediation there is no ambient tenant, so the envelope stays unscoped, identical to one written without the option. Trace and tenant follow the same rule independently.

On the way out, the in-process dispatchers restore the tenant. `EventOutboxDispatcher` and `CommandInboxDispatcher` set `Identity = ExecutionIdentity.ForTenant(envelope.TenantId)` on the mediation settings they build, so a reaction runs in the tenant of the fact that caused it. Only the tenant is restored, because a principal is never persisted on an envelope.

### Sagas

Saga correlation resolves with the envelope tenant. The saga processor hook passes `envelope.TenantId` to the correlation resolver, the correlation key carries the tenant beside the saga definition and correlation identifiers, and the storage key includes the tenant. Two tenants running the same saga definition with the same correlation identifier therefore hold separate saga state.

### Idempotency Keys

The tenant joins the idempotency key scope. When the execution identity has a tenant, the idempotency key resolver scopes the stored claim by tenant, so two tenants using one key string for one command hold separate store rows. When the execution identity has no tenant, the resolver reads the trace tenant entry in the mediation items instead, which is where the ASP.NET Core idempotency filter puts the tenant its resolver returned. Key segments are escaped before they are joined, so no two distinct tenant, scope, and key tuples produce one string. Stores are unchanged, because the scoping happens in the key the pipeline claims. This changes the persisted key for tenant-scoped claims, so a claim stored before the upgrade under an unscoped key is not found afterward. Treat the upgrade as breaking for multi-tenant idempotent commands.

### Audit Records and Segments

Audit records carry the tenant. `AuditRecord.TenantId` is filled from the trace tenant entry, which `AspNetCoreTraceEnrichmentGuard` in the ASP.NET Core integration writes from the mediation identity when the entry is missing. Hash-chain segment summaries carry `TenantId` so a segment reads as belonging to one tenant. An audit query can therefore filter by tenant, and a segment from one tenant never mixes into another tenant's chain summary.

### Tenant Metadata

Schedules and policies read per-tenant attributes through `ITenantMetadataProvider`, which answers a batch of tenant identifiers with a metadata record per known tenant: the time zone as an IANA name or `null` when unknown, the culture name or `null` when unknown, and additional attributes by name. Tenants with no record are absent from the result rather than mapping to a null value. LiteBus ships no tenant store. `UseTenancy()` registers a default provider that answers every tenant with unknown metadata, which keeps schedules running with occurrences read in UTC, and the `litebus.tenancy.metadata` diagnostic probe reports degraded while that default answers. An application with tenant records replaces the provider by registering its own `ITenantMetadataProvider` with the container.

## Next

- [Authorization](authorization.md): declare who may send a message, and order sign-in, tenant, and permission checks in one policy.
- [Execution Context and Identity](../mediation/execution-context.md): see the identity resolution order the guard checks.
- [Command Idempotency](idempotency.md): see how tenant-scoped keys interact with replayed commands.
- [Security, Encryption, and Tenancy](../operations/security-and-tenancy.md): see the operational view of tenant isolation and processor fairness.
