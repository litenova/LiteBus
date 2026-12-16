# ASP.NET Core Execution Identity

## Header

- **ID**: `hosting.aspnetcore-execution-identity`
- **Name**: ASP.NET Core execution identity
- **Maturity**: GA
- **Summary**: Resolves the LiteBus execution identity, including the tenant, from the current ASP.NET Core request claims.

## What It Does

`AddLiteBusExecutionIdentity` registers an `IExecutionIdentityProvider` that reads the current request from `IHttpContextAccessor`. The tenant identifier comes from the first configured tenant claim type carrying a non-blank value on the request principal. Without an HTTP context, the identity is anonymous with no tenant.

`ExecutionIdentityOptions.TenantClaimTypes` lists the claim types that carry the tenant identifier, in the order they are tried. The default is a single `tenant_id` entry. Configuration validates that at least one claim type is configured and every entry names a claim.

## Public Surface

### Registration

- `IServiceCollection AddLiteBusExecutionIdentity(this IServiceCollection services, Action<ExecutionIdentityOptions>? configure = null)`

### Configuration

- `ExecutionIdentityOptions.TenantClaimTypes` (default `["tenant_id"]`): the ordered claim types that carry the tenant identifier

The registration adds `IHttpContextAccessor`, registers the options as a singleton, and registers `IExecutionIdentityProvider` as scoped through `HttpContextExecutionIdentityProvider`.

## Packages

- `LiteBus.Extensions.AspNetCore`

## Requires

- `hosting.add-lite-bus-microsoft-di` or `hosting.add-lite-bus-autofac`

## Invariants

- The first configured claim type carrying a non-blank value wins.
- A request with no tenant claim resolves an identity with no tenant.
- A missing or blank HTTP context resolves the anonymous identity.

## Non-Goals

- Authentication. The host still owns sign-in. This registration only reads claims from the current request.

## Observability

The resolved tenant flows onto mediations as execution identity, for example through [ASP.NET Core trace enrichment](aspnetcore-trace-enrichment.md).

## Test Coverage

Source: `tests/LiteBus.Extensions.UnitTests/AspNetCore/Version8/HttpContextExecutionIdentityProviderTests.cs`

| Test method | Verifies |
| --- | --- |
| `GetCurrentIdentity_WithTenantClaim_ReturnsPrincipalAndTenant` | A tenant claim resolves the principal and tenant |
| `GetCurrentIdentity_WithOrderedClaimTypes_ReturnsFirstNonBlankValue` | The first non-blank configured claim wins |
| `GetCurrentIdentity_WithoutTenantClaim_ReturnsPrincipalWithoutTenant` | A request with no tenant claim has no tenant |
| `GetCurrentIdentity_WithoutHttpContext_ReturnsAnonymous` | Without an HTTP context the identity is anonymous |
| `AddLiteBusExecutionIdentity_UsesTenantIdClaimByDefault` | The default claim type is `tenant_id` |

## References

- [ASP.NET Core trace enrichment](aspnetcore-trace-enrichment.md)
