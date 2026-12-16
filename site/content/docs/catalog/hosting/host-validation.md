# LiteBus Host Validation

## Header

- **ID**: `hosting.host-validation`
- **Name**: LiteBus host validation
- **Maturity**: GA
- **Summary**: Validates a composed LiteBus host from a built service provider, collecting every composition failure in one run.

## What It Does

`LiteBus.Runtime.Extensions.Microsoft.Hosting` validates a host composition by resolving its registrations from an already built service provider, without starting or running anything. `ValidateLiteBusHost` throws `LiteBusHostValidationException` when validation finds problems. The exception carries every failure, so one run reports all composition mistakes instead of stopping at the first. `ValidateLiteBusHostWithResult` answers the same outcome as a `LiteBusHostValidationResult` without throwing.

`LiteBus.Testing.Hosting` provides the twin entry points `LiteBusHostValidation.Validate(IServiceCollection)` and `LiteBusHostValidation.ValidateWithResult(IServiceCollection)`, with options overloads. Those build and dispose their own provider with scope and build validation enabled, so call them on a composition built only for the test, never on a collection the host builds afterwards. Inside a host, call `ValidateLiteBusHost` on the built host's `Services` instead.

## Public Surface

### Registration

- `void ValidateLiteBusHost(this IServiceProvider services)`
- `void ValidateLiteBusHost(this IServiceProvider services, LiteBusHostValidationOptions? options)`
- `LiteBusHostValidationResult ValidateLiteBusHostWithResult(this IServiceProvider services)`
- `LiteBusHostValidationResult ValidateLiteBusHostWithResult(this IServiceProvider services, LiteBusHostValidationOptions? options)`
- `LiteBusHostValidationResult(IReadOnlyList<string> Failures, IReadOnlyList<string> SkippedRoundTrips)`
- `LiteBusHostValidationException`: carries `Failures`, one entry per problem found

### Configuration

`LiteBusHostValidationOptions` selects which checks run:

| Option | Default | Check |
| --- | --- | --- |
| `ValidateRegistrations` | `true` | Every LiteBus host registration resolves from the root provider |
| `ValidateContractRoundTrips` | `true` | Every registered durable message contract survives a serialize and deserialize round trip with its values intact |
| `ValidateEventConsistency` | `true` | Every event the outbox stages has a registered message contract and a subscribed handler |
| `ValidateDomainEventCompleteness` | `false` | Every decided domain event declares exactly one outbox decision with no duplicates, and every non-ignored persisted event contract has a subscribed handler |
| `FailOnMissingSample` | `true` | A contract no sample factory can sample fails validation. When `false`, its round trip is reported on `SkippedRoundTrips` instead |

A skipped round trip is not a failure. The contract was never serialized, so nothing about its serializer coverage is known. Each skipped entry carries the same diagnosis a failure would have carried.

## Packages

- `LiteBus.Runtime.Extensions.Microsoft.Hosting`
- `LiteBus.Testing.Hosting` for the `IServiceCollection` twin entry points

## Requires

- `hosting.microsoft-hosting-bridge`
- `hosting.host-manifest`

## Invariants

- Validation collects every failure before `LiteBusHostValidationException` is thrown.
- Contract round-trip, event consistency, and domain-event completeness checks skip silently when messaging was not composed.
- A factory exception and a serialization failure fail validation even when `FailOnMissingSample` is `false`.
- Calling `ValidateLiteBusHost` twice passes and leaves the provider usable.

## Non-Goals

- Starting hosted services or making broker or database connections.
- Autofac host validation. The `IServiceCollection` twin in `LiteBus.Testing.Hosting` validates a Microsoft DI composition.

## Observability

Validation failures are reported through the exception or result value, not through metrics.

## Test Coverage

Source: `tests/LiteBus.Runtime.UnitTests/Hosting/LiteBusHostValidationTests.cs`

| Test method | Verifies |
| --- | --- |
| `Validate_ValidCompositionWithBackgroundService_ShouldNotThrow` | A valid composition passes validation |
| `Validate_BackgroundServiceWithUnregisteredDependency_ShouldReportThatDependency` | An unregistered dependency is reported |
| `Validate_TwoIndependentProblems_ShouldListBoth` | Every failure is collected in one run |
| `ValidateLiteBusHost_ValidCompositionWithValidateScopes_ShouldNotThrow` | Validation passes with scope validation enabled |
| `ValidateLiteBusHost_CalledTwice_ShouldPassAndLeaveProviderUsable` | Validation can run twice on one provider |

## References

- [Microsoft hosting bridge](microsoft-hosting-bridge.md)
- [Manual startup and loop execution](manual-host-execution.md)
