# Testing

LiteBus applications are tested at several levels: one message's pipeline through the mediation harness, processors through in-memory storage, custom adapters through shared contract suites, and broker paths through the durable transport integration matrix. This page covers each level.

For the contributor reference (executor inventory, folder layout, fixtures, environment variables, coverage matrices, and the coverage gate), see [Integration Tests](integration-tests.md).

## Testing One Message's Pipeline

`MediationHarness`, from `LiteBus.Testing.Mediation`, runs the shipped pipeline over handler instances the test builds. It needs no host, container, or database:

```csharp
var result = await MediationHarness.For<CloseOrganizationCommand>()
    .With(new AuthorizationGuard<CloseOrganizationCommand>(metadata, authorizer))
    .RunAsync(command).ConfigureAwait(false);

result.Outcome.Should().Be(MediationOutcome.Denied);
result.StagesRun.Should().Equal(PreStage.Guard);
result.MainHandlerRan.Should().BeFalse();
```

`StagesRun` records the stages that ran in order. Stages with no registered handler are skipped and absent from the list.

`MediationHarnessResult` also carries `Reason`, `Code`, `Failures`, `Value`, and `MainHandlerRan`, with `IsSuccess`, `IsDenied` and `IsInvalid` for the common assertions. `MainHandlerRan` is separate from the outcome because that is the question a test of a guard asks.

| Member | Use |
| --- | --- |
| `MediationHarness.For<TMessage>()` | Start a harness for one message type |
| `.With(handler)` / `.With(params object[])` | Add handler instances, registered by concrete type exactly as a host would |
| `.WithTags(params string[])` | Run under mediation tags, so tag filtering can be asserted |
| `.RunAsync(message)` | Run a message that produces no result |
| `.RunAsync<TResult>(message)` | Run a message that produces one, and read `Value` |
| `.EvaluateAsync(message)` | Ask the decision stages without performing the message |

Refusals are reported in the result, not thrown. Faults propagate, so a broken handler fails the test.

Each harness builds its own registry, so registrations do not leak between tests. Supply handler instances directly, constructing the handler under test with its test doubles.

What it deliberately leaves out is composition. It registers instances directly, so it proves nothing about a registration a host would reject, a module graph, or a container lifetime. Assert those against a host, which is what [Application Testing](application-testing.md) covers.

## InMemory Storage

The InMemory storage packages implement all store roles in one thread-safe class and use `TimeProvider` for lease expiry simulation. Full setup recipes (inbox and outbox registration, lease and retry simulation through a manual clock, and binding every store role to one shared instance) live in [Testing Durable Messaging](application-testing.md#testing-durable-messaging).

## Deterministic Durable Messaging Tests

`ProcessorPassHelpers` runs one processor pass or drains until no visible work remains. `OutboxTestHarness`, from `LiteBus.Testing.DurableMessaging`, adds typed staged-envelope reads and one-hop delivery over a composed host, and `OutboxTestEnvelope<TEvent>` from the same package pairs each deserialized payload with its stored envelope row. `SagaTestHelpers`, also from `LiteBus.Testing.DurableMessaging`, wakes due sagas without a background processor. `LiteBus.Testing.Hosting` disables LiteBus background services for deterministic hosts and waits for a running outbox to settle without polling sleeps. Full recipes with code examples live in [Application Testing](application-testing.md#deterministic-outbox-and-saga-delivery).

| Helper | Use |
| --- | --- |
| `OutboxTestHarness.ReadStagedAsync<TEvent>(status, tenantId, handler)` | Read staged envelopes with payloads deserialized as `TEvent` through the host serializer |
| `OutboxTestHarness.ReadDeadLettersAsync<TEvent>()` | Read dead-lettered envelopes with `AttemptCount`, `LastError`, and `ContractName` for failure assertions |
| `OutboxTestEnvelope<TEvent>` | Pair a deserialized `Message` payload with its stored `Envelope` row, carrying status, attempt count, last error, and contract fields, as returned by `ReadStagedAsync<TEvent>` and `ReadDeadLettersAsync<TEvent>` |
| `OutboxTestHarness.DeliverOneHopAsync(ignoreVisibilityDelay, maxVisibilityAhead)` | Deliver only the pending and failed envelopes captured when the call starts, leaving follow-on envelopes staged by reactions pending |
| `OutboxTestHarness.DrainAllAsync(ignoreVisibilityDelay, maxPasses)` | Deliver captured envelopes pass by pass until no captured work remains visible |
| `OutboxTestHarness.RedeliverAsync(messageId)` | Replay one `Published` envelope through the real dispatcher with its stored bytes, without mutating the stored row |
| `SagaTestHelpers.RunDueSagaWakeupsAsync(provider)` | Deliver due saga orchestrator wakeup envelopes at the provider clock time |
| `SagaTestHelpers.ResumeSagaAsync(provider, sagaDefinitionId, correlationKey, tenantId)` | Enqueue and deliver one saga wakeup so the owning runner resumes the saga |
| `services.DisableLiteBusBackgroundServices()` | Remove LiteBus hosted service registrations after `AddLiteBus` and before the host builds, then drive passes explicitly |
| `LiteBusHostedServiceExtensions.WaitForOutboxIdleAsync(provider, timeout)` | Wait until no immediate dispatch is in flight and no pending, publishing, or failed envelope blocks the outbox |
| `IAuditLinker.SweepAsync(TimeSpan.Zero)` | Link pending audit records in a deterministic test host without reflection or the sweep background service |

## Shared Store Contract Tests

`LiteBus.Storage.Testing` is a packable test-support package. It defines abstract `InboxStoreContractTests` and `OutboxStoreContractTests` suites that custom adapter authors can inherit in their own xUnit projects. The source project remains under `tests/LiteBus.Storage.Testing/` so the same suites run against LiteBus providers in this repository.

## Shared Transport Contract Tests

`LiteBus.Transport.Testing` is a packable xUnit test-support package for transport adapter authors. Derive from `TransportContractTests` and return an isolated `TransportContractContext` for each scenario. The inherited suite verifies payload and metadata round trips, explicit redelivery, and pre-publication cancellation. LiteBus runs it against `LiteBus.Transport.InMemory` in unit tests and against RabbitMQ, Kafka, SQS on LocalStack, and Azure Service Bus on the emulator in `LiteBus.Transport.IntegrationTests`. Third-party adapters should run it against their real broker in CI.

## PostgreSQL Integration Tests

PostgreSQL storage integration tests use Testcontainers with `postgres:16-alpine`. They validate current-version creation, column and type drift, lease fencing, and migration-owned schema contracts.

### Example Registration

```csharp
services.AddLiteBus(builder =>
{
    builder.AddMessaging(_ => { });
    builder.AddCommands(c => c.Register<MyCommandHandler>());

    builder.AddInbox(inbox =>
    {
        inbox.Contracts.Register<MyCommand>("my.command", 1);
        inbox.UsePostgreSqlStorage(pg => pg.UseDataSource(dataSource));
        inbox.UseInProcessDispatch();
    });
});
```

## Durable Transport Integration Tests

`LiteBus.Durable.IntegrationTests` (`tests/LiteBus.Durable.IntegrationTests/`) is the unified broker matrix for InMemory, Kafka, AWS SQS, Azure Service Bus (emulator plus optional live namespace), and AMQP. Tests are grouped in `Ingress/`, `Dispatch/Inbox/`, `Dispatch/Outbox/`, and `Registration/` subfolders by broker. Fast InMemory wire tests are tagged `TransportFast`.

Kafka, LocalStack, and AMQP scenarios use `TransportDocker`. Azure emulator and optional live tests use `TransportAzure`. Registration smoke (`Registration/BrokerDispatchIngressRegistrationTests.cs`) has no category trait and runs in the final Integration Tests CI batch.

The sample composition smoke test (`LiteBusV6CompositionSmokeTests`) lives in `LiteBus.Runtime.UnitTests`, not in the durable matrix.

AMQP dispatch and ingress tests use Testcontainers with RabbitMQ and LavinMQ images. Wire-level ingress scenarios, including batch accept and broker failure coverage, live in `LiteBus.Durable.IntegrationTests` under `Ingress/Amqp/` and `Dispatch/Inbox/Amqp/`. Low-level AMQP publish/consume/ack behavior without inbox/outbox lives in `LiteBus.Transport.IntegrationTests/Amqp/`.

Scenario matrices, the project map, fixtures, and environment variables live in [Integration Tests](integration-tests.md), which is the only matrix reference.

### Ack Policy (Ingress)

`TransportInboxIngressConsumer` discards (does not requeue) when acceptance throws:

- `MessageContractNotRegisteredException`
- `InboxDispatchException` (missing or invalid transport headers)
- `InboxIngressException`
- `MessageSerializationException`
- `InvalidOperationException`, `ArgumentException`, `FormatException`, `JsonException`
- `OperationCanceledException` (only when the delivery token is cancelled for host shutdown)

`IngressAckPolicy` unwraps `TargetInvocationException` and single-item `AggregateException` wrappers, then inspects the whole inner exception chain, so a serializer that wraps a malformed payload in `MessageSerializationException` still discards the delivery. An `OperationCanceledException` discards only when the delivery token is cancelled for host shutdown; a cancellation from an internal acceptance timeout requeues. Storage failures such as `InboxStorageException` requeue as transient outages. All other failures honor `RequeueOnFailure` (default `true`). Unit coverage lives in `LiteBus.Inbox.UnitTests/Ingress/TransportInboxIngressConsumerTests.cs`.

### CI Filters

```bash
# Fast subset (no Docker): durable matrix only
dotnet test tests/LiteBus.Durable.IntegrationTests --filter "Category=TransportFast"

# Kafka + LocalStack SQS + AMQP (Docker required)
dotnet test tests/LiteBus.Durable.IntegrationTests --filter "Category=TransportDocker"

# Azure Service Bus emulator + optional live overlay (Docker required for emulator)
dotnet test tests/LiteBus.Durable.IntegrationTests --filter "Category=TransportAzure"

# Same filters across the full solution (matches CI)
dotnet test LiteBus.slnx --filter "Category=TransportFast"
dotnet test LiteBus.slnx --filter "Category=TransportDocker"
dotnet test LiteBus.slnx --filter "Category=TransportAzure"
```

Optional live Azure tests additionally require `LITEBUS_TEST_AZURE_SERVICEBUS_CONNECTION_STRING` and `LITEBUS_TEST_AZURE_SERVICEBUS_QUEUE`.

## Next

See [Integration Tests](integration-tests.md) for the full project and scenario reference, [Documentation Semantic Validation](../contributing/semantic-validation.md) for executable documentation anchors, [Cookbook and Scenarios](../getting-started/cookbook.md), or the [Migration Guide](../migration/v6.md).
