# ASP.NET Core Integration

You register execution identity, idempotency keys, problem details, and OpenAPI support for ASP.NET Core endpoints. Each feature reads the current request once and hands the value to mediation, so endpoints stop copying the principal, the tenant, and the key by hand. Refusals and faults then answer in one problem shape on the result path and the exception path.

Prerequisites: [Execution Context and Identity](../mediation/execution-context.md), [Command Idempotency](../policies/idempotency.md), and [Decisions and Refusals](../mediation/decisions-and-refusals.md).

## Why and When to Use

Without this package, each endpoint solves four request concerns itself. You copy `HttpContext.User` into mediation settings, you read the tenant claim by hand, you validate the idempotency header, and you map every refusal to a status code in the endpoint. The copies drift: one endpoint forgets the tenant, one maps a validation failure to 400 while a sibling maps it to 422, and a generated client never learns that a problem response carries a `code`.

You use execution identity when guards, authorization policies, tenancy checks, or audit actor resolution must observe the request caller. You use the idempotency-key filter when a client retries a payment or order placement with an `Idempotency-Key` header and expects the recorded answer. You use problem details on every endpoint that sends commands, queries, or events to LiteBus callers. You use the OpenAPI transformer when the host serves an OpenAPI document and generated clients must describe the problem members LiteBus sends.

You do not use the identity provider for a mediation that must run as a named system caller, such as a sign-in callback. You pass an explicit identity on the mediation settings for that case. You do not use the header filter for queries or events. The filter keys commands only, and only a command declared with `IdempotencyDeclaration.KeyedByContext()` reads the header.

| Concern | Use when | Skip when |
| --- | --- | --- |
| Execution identity | Caller and tenant come from the request | Caller is a transient sign-in principal |
| Idempotency-Key filter | Client retries a command by header | Command derives its key from its body |
| Problem details | Endpoint sends through LiteBus | Endpoint owns a fixed response contract |
| OpenAPI transformer | Host serves `MapOpenApi()` | Host serves no OpenAPI document |

Reference `LiteBus.Extensions.AspNetCore` for execution identity, the idempotency-key filter, problem details, trace enrichment, and management endpoints. Reference `LiteBus.Extensions.AspNetCore.OpenApi` only when the host serves OpenAPI. The OpenApi package references the AspNetCore package and `Microsoft.AspNetCore.OpenApi`.

## Supply the Caller and Tenant from the Request

`AddLiteBusExecutionIdentity` registers `HttpContextExecutionIdentityProvider` as the `IExecutionIdentityProvider` the mediator reads when a mediation carries no explicit identity. The provider reads `HttpContext.User` as the calling principal. It reads the tenant from the first claim type named by `ExecutionIdentityOptions.TenantClaimTypes` that carries a non-blank value. The default list holds one `tenant_id` entry.

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| `AddLiteBusExecutionIdentity()` | Required for request identity | Guards see no request caller |
| Tenant claim entry | Required when tenants apply | `tenancy.required` denial answers |
| `UseTenancy()` on messaging | Required for tenant-required messages | Tenant requirement is never checked |

```csharp
services.AddLiteBusExecutionIdentity(options =>
{
    options.TenantClaimTypes = ["session_tenant", "tenant_id"];
});

services.AddLiteBus(builder =>
{
    builder.AddMessaging(messaging => messaging.UseTenancy());
    builder.AddCommands(commands =>
    {
        commands.RegisterFromAssembly(typeof(PlaceOrderCommand).Assembly);
    });
});
```

List claims in the order you want them tried. A cookie session claim beats a bearer token claim when `session_tenant` comes first, and a blank first claim falls through to the next entry. A null list, an empty list, or a blank entry throws from `AddLiteBusExecutionIdentity` at registration. An empty list would drop tenants present in claims silently, so the registration treats it as a configuration fault.

When no HTTP context is available, the identity is `ExecutionIdentity.Anonymous`. The principal passes through as the request carries it, including an unauthenticated principal, so authorization policies observe the caller instead of a filtered copy. A missing tenant claim means no tenant: the identity reports `HasTenant` as false, and a message that declares a required tenant is denied with `tenancy.required`. Only the tenant travels onto durable envelopes. A principal is never persisted, so a reaction restored from an envelope runs in the tenant of the fact with no caller.

The mediator resolves the provider from the dispatch scope, which is a sibling of the request scope rather than a child of it. A request-scoped holder that your authentication code fills resolves as a fresh instance with no state inside the provider. An implementation that reads such a holder compiles and always observes the default, so every request resolves as `Anonymous` with no error. Stamp the caller and tenant onto claims or the HTTP context so the provider reads them there. A custom provider still bridges through `IHttpContextAccessor` and claims for the same reason.

The provider passes a transient sign-in principal through unfiltered. A mediation started from an OpenID Connect callback endpoint would attribute the work to that transient caller. Pass an explicit identity on the settings for those endpoints:

```csharp
endpoints.MapPost("/sign-in/complete", async (HttpContext context, ICommandMediator mediator, ConfirmSignInCommand command, CancellationToken cancellationToken) =>
{
    var settings = new CommandMediationSettings { Identity = ExecutionIdentity.Anonymous };
    var result = await mediator.TrySendAsync(command, settings, cancellationToken).ConfigureAwait(false);
    return result.ToHttpResult(context, () => Results.Ok());
});
```

An explicit identity on the settings wins over the provider. A mediation nested inside another mediation also wins over the provider, because the resolution order prefers both. Forgetting the explicit identity on a sign-in path is silent: the mediation runs as the transient caller with no error.

Call `AddAspNetCoreTraceEnrichment()` on the LiteBus builder in the same composition to copy the request trace identifier and the mediation tenant onto every mediation, so audit records and staged outbox envelopes carry them. The stage runs as an open generic guard and leaves a value another stage already supplied alone. Call `AddMessaging` in the same composition, because modules that depend on messaging require it and do not register it for you. A repeated call adds the stage once.

## Key a Command by the Idempotency-Key Header

`WithIdempotencyKey` is an endpoint filter. It reads the `Idempotency-Key` request header, validates the value, and stores it in `HttpContext.Items` for the invocation. The endpoint copies it into `CommandMediationSettings` with the settings extension. `IdempotencyKeyGuard` then stores it as a `SuppliedIdempotencyKey` for the idempotency shortcut. A client retry with the same key is answered from the idempotency store without running the handler again. Two hosts share the answer only when both hosts use the same `IIdempotencyStore`.

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| Declare `KeyedByContext()` | Required | Shortcut faults on the missing key |
| Register `IdempotencyKeyGuard` | Required | Header key never reaches the shortcut |
| `EnableIdempotency()` with a store | Required | No claim or replay storage exists |
| `.WithIdempotencyKey()` filter | Required for header keys | Endpoint runs without a key |
| Settings `.WithIdempotencyKey(context)` | Required in the endpoint | Guard sees no key to hand forward |

Declare the command definition next to the command. Set a fingerprint when the declaration replays results, so a repeat that reuses a predictable key for a different payment amount is denied instead of answered with the stored result:

```csharp
public sealed class PlaceOrderCommandIdempotencyDefinition : IIdempotencyDefinition<PlaceOrderCommand>
{
    public IdempotencyDeclaration Idempotency
    {
        get
        {
            var declaration = IdempotencyDeclaration.KeyedByContext()
                .WithFingerprint<PlaceOrderCommand>(command => $"{command.CustomerId}:{command.TotalAmount}");
            return declaration with { Scope = "orders.place", ReplayResult = true };
        }
    }
}
```

Register the guard once on the command module and enable idempotency. Add the filter to the endpoint or to a route group that covers every command endpoint in the group:

```csharp
services.AddLiteBus(builder =>
{
    builder.AddMessaging(_ => { });
    builder.AddCommands(commands =>
    {
        commands.RegisterFromAssembly(typeof(PlaceOrderCommand).Assembly);
        commands.Register<IdempotencyKeyGuard>();
        commands.EnableIdempotency();
    });
});

endpoints.MapPost("/orders", async (HttpContext context, ICommandMediator mediator, PlaceOrderCommand command, CancellationToken cancellationToken) =>
{
    var settings = new CommandMediationSettings().WithIdempotencyKey(context);
    var result = await mediator.TrySendAsync(command, settings, cancellationToken).ConfigureAwait(false);
    return result.ToHttpResult(context, () => Results.Ok());
}).WithIdempotencyKey();
```

For a result-producing command, pass the produced value through with `result.ToHttpResult(context, value => Results.Ok(value))`. A repeat answered from the store then receives the recorded result.

| Setting | Default | Effect |
| --- | --- | --- |
| `HeaderName` | `Idempotency-Key` | Header the filter reads |
| `RequireHeader` | `true` | Missing header answers 400, endpoint skipped |
| `MaxKeyLength` | `255` | Longer key answers 400, endpoint skipped |
| `TenantResolver` | unset | Set on multi-tenant endpoints |

Set `RequireHeader` to `false` when the key is optional and the endpoint proceeds without one. A blank header counts as missing. When several values arrive under one header name, the first value wins. A blank header name throws `ArgumentException` and a non-positive length limit throws `ArgumentOutOfRangeException`, both from `WithIdempotencyKey` at startup.

Set `TenantResolver` on a multi-tenant endpoint so the stored key is prefixed by the calling tenant:

```csharp
group.WithIdempotencyKey(options =>
{
    options.TenantResolver = context => context.User.FindFirst("tenant_id")?.Value;
});
```

Without a tenant scope, two tenants that send one key string for one command share a store row. One tenant's repeat is then answered with the other tenant's stored result whenever the fingerprints match or either side carries none. A blank or missing tenant resolves to no tenant scope, so a single-tenant endpoint leaves the resolver unset.

The guard always allows and leaves a key another stage already supplied alone. A mediation that carries no key passes through untouched. Indirect guards run before command-specific direct guards, so the header key is present when a direct guard runs. A command-specific guard that derives its own key keeps precedence only when it overwrites the value unconditionally. A guard that sets a key only when none is present yet silently loses to the header.

Sending a `KeyedByContext()` command without the filter, or without the guard, ends in `IdempotencyConfigurationException` from the shortcut. The shortcut will not fall back to a generated key, because a generated key would make every delivery look distinct.

## Answer Refusals as RFC 9457 Problem Details

An endpoint that sends through `TrySendAsync` answers with `ToHttpResult`. An endpoint that sends through the throwing `SendAsync` relies on `LiteBusExceptionHandler`. Both paths write the same shape through the same catalog: the mapped status and title, the refusal detail, a `code` extension with the refusal code, a problem `type`, the request path as instance, and the request trace identifier as `traceId`. An invalid result carries its validation failures as an `errors` extension. A mediation fault answers 500 on both paths.

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| `ToHttpResult` on the result path | Required for `TrySendAsync` | Caller maps the outcome by hand |
| `AddLiteBusExceptionHandler()` | Required for `SendAsync` | Mediation exceptions reach the default handler |
| `AddProblemDetails()` | Optional | Handler writes the same shape directly |
| `UseExceptionHandler()` | Required with the handler | Registered handler never runs |

```csharp
services.AddProblemDetails();
services.AddLiteBusExceptionHandler();

services.AddLiteBus(builder =>
{
    builder.AddMessaging(_ => { });
    builder.AddCommands(commands =>
    {
        commands.RegisterFromAssembly(typeof(PlaceOrderCommand).Assembly);
    });
});

app.UseExceptionHandler();

endpoints.MapPost("/orders", async (HttpContext context, ICommandMediator mediator, PlaceOrderCommand command, CancellationToken cancellationToken) =>
{
    var result = await mediator.TrySendAsync(command, cancellationToken: cancellationToken).ConfigureAwait(false);
    return result.ToHttpResult(context, () => Results.Ok());
});
```

For a result-producing command, pass the value through with `result.ToHttpResult(context, value => Results.Ok(value))`. A mediation that ran or was answered from the idempotency store runs the `onSuccess` callback. `ToHttpResult` also accepts a caller-supplied catalog and options that override the registered instances for that call.

### Resolve a Code Through the Catalog

`IRefusalProblemCatalog` resolves a refusal code in a fixed order. The exact code mapping wins first. The longest prefix mapping wins next, where a code ending in `.*` covers every code under that prefix and does not match its own bare prefix. The outcome default wins next. The 400 fallback wins last. A pattern with `*` anywhere other than the trailing `.*` throws `ArgumentException` at registration.

| Refusal | Status |
| --- | --- |
| Missing declaration, authorization denial, missing tenant | 403 Forbidden |
| Caller not signed in | 401 Unauthorized |
| `validation.*` failure | 422 Unprocessable Content |
| Concurrency conflict | 409 Conflict |
| Idempotency key another delivery still holds | 409 Conflict |
| Idempotency key reused for different content | 422 Unprocessable Content |
| No mapping | Outcome default, then 400 fallback |

Both outcome defaults start as the fallback answer. `MapInvalid` sets the mapping for an invalid refusal with no code mapping. `MapDenied` sets the mapping for a denied refusal. An identical repeat of either call is a no-op that keeps the first default. A conflicting repeat throws `LiteBusConfigurationException`. Call `ReplaceInvalid` or `ReplaceDenied` to override a default deliberately:

```csharp
var catalog = RefusalProblemCatalog.CreateDefault();
catalog.Map("orders.limit-exceeded", StatusCodes.Status409Conflict, "Order limit exceeded", "orders");
catalog.Map("orders.*", StatusCodes.Status400BadRequest, "Invalid order request", "orders");
catalog.ReplaceInvalid(StatusCodes.Status400BadRequest, "Invalid request");
services.AddSingleton<IRefusalProblemCatalog>(catalog);
```

Registrations follow one conflict rule for code mappings as well. Mapping a pattern with the same status code and title is a no-op that keeps the first contributor. Mapping it to a different status code or title throws `LiteBusConfigurationException` naming the pattern and both mappings. A deliberate override calls `Replace`. `RefusalProblemCatalog.Default` is shared by the process, so map on a catalog built by `CreateDefault` and register that instance. Extending the shared default changes answers process-wide.

A host that registers product codes on the messaging builder seeds the catalog from the composed registry instead of mapping each code twice:

```csharp
services.AddLiteBus(builder =>
{
    builder.AddMessaging(messaging =>
    {
        messaging.Refusals.Map("orders.limit-exceeded", RefusalKind.Conflict, "Order limit exceeded", retryable: false, owner: "orders");
    });
});
services.AddRefusalProblemCatalog();
```

`AddRefusalProblemCatalog` builds the singleton catalog from the composed `IRefusalCatalog` when first resolved, so the LiteBus defaults and the product codes arrive together. An optional callback maps HTTP-only codes afterward. When the application registered its own catalog, that registration wins. When messaging was never composed, resolving the catalog throws naming `AddMessaging` instead of answering from an empty catalog. The entry kind decides the status: denial answers 403, invalid input answers 422, conflict answers 409, missing resource answers 404, and unavailable dependency answers 503. A caller that is not signed in answers 401 instead of the denial status, because asking an unsigned caller to authenticate is an HTTP concern the neutral kind cannot express. `RefusalProblemCatalog.CreateFrom` builds a catalog from the registry without the service collection, for a host that registers the catalog by hand.

### Render Validation Errors and the Problem Type

`RefusalProblemOptions` controls the wire shape on both paths. `IncludeRefusalCode` defaults to `true` and writes the `code` extension. Set it to `false` to omit the extension. `TypeFormatter` defaults to `UrnProblemTypeFormatter`, which answers `urn:litebus:` plus the code with dots replaced by colons, and the outcome identifier for a refusal without a code. `DocumentationUrlProblemTypeFormatter` answers a documentation URL template with a `{code}` placeholder. A template without the placeholder throws `ArgumentException`. `AboutBlankProblemTypeFormatter` answers `about:blank` for every refusal while the mapped status and title stay as mapped.

`ValidationErrors` defaults to `DictionaryValidationErrorsWriter`. It writes `errors` keyed by failure member, with message-level failures under an empty key, and writes `errorCodes` beside it with each failure code aligned by index to its message. `ArrayValidationErrorsWriter` writes one entry per failure with the message as `detail`, the member as a JSON pointer, and the failure code. `FieldValidationErrorsWriter` writes one object per failure under a configurable extension name with `field`, `code`, and `message` members, for a client that renders a message and branches on a code per field. The writers run only for an invalid outcome with at least one failure. `Enricher` defaults to `NullProblemDetailsEnricher`. An `IProblemDetailsEnricher` implementation runs after the status, title, detail, type, code, and validation errors are written, and can replace or project any of them. Localization belongs to the application behind that port.

```json
{
  "status": 422,
  "title": "Request validation failed",
  "type": "urn:litebus:validation:order:quantity",
  "code": "validation.order.quantity",
  "errors": {
    "Quantity": ["Quantity must be positive."],
    "": ["The order total does not match its lines."]
  },
  "errorCodes": {
    "Quantity": ["validation.order.quantity"],
    "": [null]
  }
}
```

```csharp
services.AddSingleton(new RefusalProblemOptions
{
    TypeFormatter = new DocumentationUrlProblemTypeFormatter("https://errors.example.com/{code}"),
    ValidationErrors = ArrayValidationErrorsWriter.Default,
});
```

### Answer Unmapped Codes, Binding Failures, and Faults

A refusal code with no exact or prefix mapping follows the unmapped-code policy of its outcome. `UnmappedRefusalCode` governs denied refusals. `UnmappedValidationCode` governs invalid refusals. `UseFallback`, the default of both, answers the outcome default with the refusal detail and still reports the code in the response and the log. `TreatAsServerError` answers 500 with the `about:blank` problem type and logs the unmapped code at error level, for a contract that fails fast on missing product mappings. Keep denial codes strict and validation codes on the fallback unless every validation code is mapped, because a validation code names a field and a validator rather than a product rule. A refusal without a code always uses the outcome default, because there is no mapping to miss.

`RefusalProblemOptions` registered in request services governs both paths. `LiteBusExceptionHandlerOptions` applies only when none is registered. `AddLiteBusExceptionHandler` seeds shared options with its unmapped-code policies so the result path and the exception path answer with one policy.

Set `HandleRequestBindingFailures` to answer a `BadHttpRequestException` or a malformed-JSON `JsonException` as an invalid problem through the same factory, writer, enricher, and problem-details service. Set `HandleUnhandledExceptions` to answer any other exception as a 500 failed problem. With `IncludeUnhandledExceptionDetails` off, the default, the problem carries the generic server-error detail so internals never leak to callers. With it on, the detail is the exception message, for hosts that log the full problem body. The binding answer runs before the unhandled answer, so a binding failure keeps its invalid outcome when both switches are on.

```csharp
services.AddLiteBusExceptionHandler(options =>
{
    options.UnmappedRefusalCode = UnmappedRefusalCode.TreatAsServerError;
    options.HandleRequestBindingFailures = true;
    options.RequestBindingFailureCode = "validation.invalid-input";
    options.HandleUnhandledExceptions = true;
    options.UnhandledExceptionCode = "internal-error";
    options.IncludeUnhandledExceptionDetails = false;
});
```

A `MessageFaultException` reports a configuration or dependency failure an operator must fix, such as a missing permission lookup or an unreachable store. A fault is never a refusal, so refusal rewriting cannot turn it into a caller-actionable end. `LiteBusExceptionHandler` answers it as 500 with the `Internal server error` title and logs it at error level. The result path treats a `Failed` outcome the same way and bypasses the catalog. `RefusalProblemOptions.IncludeFaultReason` defaults to `false`, so a failed answer carries the generic fault detail and never the fault reason. Set it to `true` only where the fault reason is safe to show callers.

The catalog maps refusals only, and it has no exception-mapping member. A domain exception a handler raises becomes a refusal inside the mediation pipeline through a registered exception translator before the HTTP layer sees it, so HTTP, gRPC, and in-process callers observe the same refusal. The handler in `LiteBusExceptionHandler` uses the exception reason and code for a denied exception. For an invalid exception it joins every failure message as the reason, and uses the single failure code as the code only when there is exactly one failure. Every other exception returns `false` without writing, unless one of the opt-ins above answers it.

## Describe Problem Responses in OpenAPI

The OpenAPI document ASP.NET Core generates describes `ProblemDetails` with `type`, `title`, `status`, `detail`, and `instance` only, so a generated client misses the members LiteBus always sends. The `LiteBus.Extensions.AspNetCore.OpenApi` package adds a document transformer that adds `code`, `traceId`, and `errors` to the problem schemas. With `IncludeRefusalCodes`, the transformer lists the refusal codes from the catalog per status code on the problem responses:

```csharp
services.AddLiteBusProblemSchema(schema =>
{
    schema.IncludeRefusalCodes = true;
});

app.MapOpenApi();
```

`AddLiteBusProblemSchema` registers the transformer through `AddOpenApi`. `LiteBusProblemSchemaOptions.ProblemSchemaNames` names the component schemas it enriches and defaults to `ProblemDetails` and `HttpValidationProblemDetails`. `RefusalCatalog` overrides the catalog the codes are read from. By default the transformer reads the catalog registered in application services, or `RefusalProblemCatalog.Default` when none is registered.

## Map Management Endpoints

The AspNetCore package also maps operator endpoints for inbox and outbox message states, processor control, and diagnostic probes. Register management options with `AddLiteBusManagement` and map the routes with `AddLiteBusManagementEndpoints()` on the endpoint route builder. Configure authentication and an authorization policy before mapping, or set `AllowAnonymousManagement` for a local demo only. The route inventory, authorization rules, and message-state operations live in [Management Endpoints and Message States](../operations/management-endpoints.md). Probe results and health reporting live in [Diagnostics, Health Checks, and Telemetry](../operations/diagnostics-and-health.md).

## Next

- [Execution Context and Identity](../mediation/execution-context.md) -- identity resolution order and what an identity carries.
- [Command Idempotency](../policies/idempotency.md) -- declarations, the shortcut, and completion handling behind the header filter.
- [Decisions and Refusals](../mediation/decisions-and-refusals.md) -- refusal codes, mappers, and exception translators in the pipeline.
- [Management Endpoints and Message States](../operations/management-endpoints.md) -- operator routes for message states and processor control.
