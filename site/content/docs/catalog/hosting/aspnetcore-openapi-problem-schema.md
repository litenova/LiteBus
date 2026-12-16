# OpenAPI Problem Schema

## Header

- **ID**: `hosting.aspnetcore-openapi-problem-schema`
- **Name**: OpenAPI problem schema
- **Maturity**: GA
- **Summary**: Adds the LiteBus problem members and, optionally, the refusal codes per status code to the generated OpenAPI document.

## What It Does

`AddLiteBusProblemSchema` registers an OpenAPI document transformer that adds the `code`, `traceId`, and `errors` members to every component schema named in `ProblemSchemaNames`. When `IncludeRefusalCodes` is set, each problem response also carries the refusal codes the catalog answers at its status code, read from `RefusalCatalog` or from the catalog registered in application services.

## Public Surface

### Registration

- `IServiceCollection AddLiteBusProblemSchema(this IServiceCollection services, Action<LiteBusProblemSchemaOptions>? configure = null)`

### Configuration

`LiteBusProblemSchemaOptions` carries:

| Option | Default | Role |
| --- | --- | --- |
| `ProblemSchemaNames` | `ProblemDetails`, `HttpValidationProblemDetails` | The component schema names the transformer enriches |
| `IncludeRefusalCodes` | `false` | Whether problem responses carry the refusal codes answered at their status code |
| `RefusalCatalog` | `null` | The catalog refusal codes are read from. `null` reads the catalog registered in application services, or the default catalog when none is registered |

## Packages

- `LiteBus.Extensions.AspNetCore.OpenApi`

## Requires

- `hosting.aspnet-problem-details` for the problem responses the schema describes

## Invariants

- Only schemas named in `ProblemSchemaNames` gain the LiteBus problem members.
- Refusal codes are listed per status code only when `IncludeRefusalCodes` is `true`.

## Non-Goals

- Registering OpenAPI itself. The host still calls the OpenAPI registration that builds the document.

## Observability

The transformer changes only the generated OpenAPI document.

## Test Coverage

Source: `tests/LiteBus.Extensions.IntegrationTests/AspNetCore/OpenApiProblemSchemaAcceptanceTests.cs`

| Test method | Verifies |
| --- | --- |
| `GetOpenApiDocument_ProblemSchemaCarriesLiteBusMembers` | The problem schema carries the LiteBus members |
| `GetOpenApiDocument_WithRefusalCodes_ProblemResponsesCarryPerStatusCodes` | Refusal codes appear per status code when enabled |
| `GetOpenApiDocument_WithoutRefusalCodes_ProblemResponsesCarryNoCodes` | No refusal codes appear when disabled |

## References

- [ASP.NET Core problem details](aspnet-problem-details.md)
