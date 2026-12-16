# Manual Startup and Loop Execution

## Header

- **ID**: `hosting.manual-host-execution`
- **Name**: Manual startup and loop execution
- **Maturity**: GA
- **Summary**: Runs startup tasks and background loops directly, without full Generic Host orchestration.

## What It Does

After composition, callers can resolve startup-task and background-service implementations directly from DI and execute them manually. This is useful for integration tests, local tooling, and targeted smoke checks.

Manual mode bypasses orchestrator ordering guarantees unless callers enforce startup-before-loop sequencing.

## Public Surface

### Invocation

- Resolve an `IStartupTask` implementation and call `RunAsync(...)`
- Resolve an `IBackgroundService` implementation and call `ExecuteAsync(...)`

### Bridge Helper

- `GetHostedServiceForBackgroundService<TBackgroundService>(this IServiceProvider serviceProvider)` needs the Microsoft hosting bridge. It produces a host adapter wrapper for one background service in Microsoft DI test flows and has no Autofac equivalent.

### Testing Helpers

`LiteBus.Testing.Hosting` provides:

- `Task StartLiteBusHostedServicesAsync(IServiceProvider provider, CancellationToken cancellationToken)`: starts every `IHostedService` resolved from the provider.
- `Task StopLiteBusHostedServicesAsync(IServiceProvider provider, CancellationToken cancellationToken)`: stops every `IHostedService` in reverse registration order.
- `IServiceCollection DisableLiteBusBackgroundServices(this IServiceCollection services)`: removes every LiteBus hosted service registration so manifest startup tasks and background services never start.
- `IHostedService GetInboxProcessorHostedService(IServiceProvider provider)`: resolves the generic-host adapter for the inbox processor loop.
- `IHostedService GetOutboxProcessorHostedService(IServiceProvider provider)`: resolves the generic-host adapter for the outbox processor loop.
- `LiteBusHostManifest AssertBackgroundServices(IServiceProvider provider, params Type[] expectedBackgroundServices)`: verifies the manifest background service types match the expected types.
- `Task WaitForOutboxIdleAsync(IServiceProvider provider, TimeSpan timeout, bool ignoreFutureVisible = true, CancellationToken cancellationToken = default)`: waits until no background immediate dispatch is in flight and no pending, publishing, or failed outbox message remains to be processed.
- `LiteBusHostValidation.Validate(IServiceCollection services)` and `LiteBusHostValidation.Validate(IServiceCollection services, LiteBusHostValidationOptions? options)`: builds a throwaway provider with scope and build validation, then resolves every LiteBus host registration. The `ValidateWithResult` entry points answer the validation result without throwing. Inside a running host, `ValidateLiteBusHost` on the built provider is the equivalent. See [LiteBus host validation](host-validation.md).

## Packages

- `LiteBus.Runtime.Abstractions`
- `LiteBus.Runtime.Extensions.Hosting`
- `LiteBus.Testing.Hosting` (Generic Host lifecycle helpers)

## Requires

- `hosting.add-lite-bus-microsoft-di` or `hosting.add-lite-bus-autofac` (`GetHostedServiceForBackgroundService<T>()` needs the Microsoft bridge)

## Invariants

- Manual mode does not run startup tasks before loops on its own.
- Root DI lifetimes still apply to resolved services.

## Non-Goals

- Production host lifecycle replacement.
- HTTP control plane for direct task and loop invocation.

## Observability

Manual execution emits the same axis-level metrics as hosted execution once loop code runs. No instrumentation exists for manual mode specifically.

## Test Coverage

### Covered Use Cases

#### `ManagementEndpointPostgreSqlIntegrationTests.Health_IncludesRegisteredDiagnosticProbe`

- **Use case**: management-endpoint coverage. A manually composed host exposes diagnostics without extra orchestrator APIs
- **Test kind**: Integration
- **Description**: starts the test host with PostgreSQL storage and management endpoints
- **Behavior**: calls `/litebus/health` after composition
- **Expected outcome**: registered probe appears with healthy status
- **Remarks**: `tests/LiteBus.Extensions.IntegrationTests/AspNetCore/ManagementEndpointPostgreSqlIntegrationTests.cs`

#### `ManagementEndpointPostgreSqlIntegrationTests.QueryInboxMessages_ReturnsPersistedRows`

- **Use case**: management-endpoint coverage. A composed host supports management reads without custom orchestrator interaction
- **Test kind**: Integration
- **Description**: accepts a command into the inbox and queries the management route
- **Behavior**: calls `/litebus/inbox/messages`
- **Expected outcome**: persisted rows are returned
- **Remarks**: `tests/LiteBus.Extensions.IntegrationTests/AspNetCore/ManagementEndpointPostgreSqlIntegrationTests.cs`

### Untested Use Cases

| Gap | Priority | Notes |
| --- | --- | --- |
| Explicit direct invocation tests for resolved `IStartupTask.RunAsync(...)` | Medium | Hosted integration flows provide most current coverage. |
| Direct invocation tests for outbox `IBackgroundService.ExecuteAsync(...)` | Medium | Unit tests cover inbox loop direct behavior more broadly than outbox manual invocation. |

### Out-of-Scope Use Cases

- Full production lifecycle without `IHost`.

## References

- [Hosted services](../../architecture/hosted-services.md)
