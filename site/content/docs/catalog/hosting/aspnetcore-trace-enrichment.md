# ASP.NET Core Trace Enrichment

## Header

- **ID**: `hosting.aspnetcore-trace-enrichment`
- **Name**: ASP.NET Core trace enrichment
- **Maturity**: GA
- **Summary**: Copies the current request trace identifier and mediation tenant onto every mediation, so audit records and staged outbox envelopes carry them.

## What It Does

`AddAspNetCoreTraceEnrichment` registers an open-generic guard stage that runs for every message in the composition, whether the mediation starts from an HTTP request or from a background loop. The guard copies the request `HttpContext.TraceIdentifier` as the correlation identifier and the mediation tenant onto the execution context. Outside a request, the correlation identifier is a version 7 identifier. A value another stage already supplied is left alone.

Register `AddLiteBusExecutionIdentity` in the same host so the tenant reads from the request claims. The composition registers the messaging module itself, so call `AddMessaging` in the same composition. A repeated call adds the stage once.

## Public Surface

### Registration

- `ILiteBusBuilder AddAspNetCoreTraceEnrichment(this ILiteBusBuilder builder)`

## Packages

- `LiteBus.Extensions.AspNetCore`

## Requires

- `hosting.add-lite-bus-microsoft-di` or `hosting.add-lite-bus-autofac`
- `hosting.aspnetcore-execution-identity` to read the tenant from request claims

## Invariants

- One call covers every message type in the composition. The guard is open generic.
- A correlation identifier or tenant another stage already supplied is left alone.
- A repeated call adds the stage once.

## Non-Goals

- Exporter configuration for the trace identifier. The value is copied onto mediation state for audit records and outbox envelopes.

## Observability

The enriched values appear on audit records and staged outbox envelopes produced by the mediation.

## Test Coverage

Source: `tests/LiteBus.Extensions.UnitTests/AspNetCore/TraceEnrichmentTests.cs`

| Test method | Verifies |
| --- | --- |
| `Send_WithHttpRequest_CopiesTraceIdentifierAndTenant` | The request trace identifier and tenant reach the mediation |
| `Send_WithoutHttpContext_GeneratesVersion7Correlation` | Outside a request, a version 7 correlation identifier is generated |
| `Send_WithPreSuppliedTraceItems_KeepsThem` | Values another stage supplied are left alone |
| `AddAspNetCoreTraceEnrichment_CalledTwice_ComposesOneStage` | A repeated call adds the stage once |

## References

- [ASP.NET Core execution identity](aspnetcore-execution-identity.md)
- [ASP.NET Core problem details](aspnet-problem-details.md)
