# Outbox InMemory Adapter

- **ID**: `storage.outbox.adapter.inmemory`
- **Package**: `LiteBus.Outbox.Storage.InMemory` (feature bridge)
- **Shared dependency**: None. The store is in-process and has no external database dependency.
- **Summary**: A thread-safe in-process `InMemoryOutboxStore` implements all outbox store roles under a process-wide lock, for tests and samples that run without a database.

## Interface Methods

| Interface | Methods used in adapter |
| --- | --- |
| `IOutboxStore` | `AddAsync`, `AddBatchAsync` |
| `IOutboxLeaseStore` | `LeasePendingAsync`, `RenewLeaseAsync`, `ReleaseLeaseAsync` (via `ILeaseRenewable`) |
| `IOutboxTargetedLeaseStore` | `LeaseByIdAsync`, `ReleaseByIdAsync` |
| `IOutboxStateWriter` | `PersistAsync` |
| `IOutboxDeadLetterStore` | `RequeueAsync` |
| `IOutboxRetentionStore` | `DeletePublishedOlderThanAsync` |
| `IOutboxDiagnosticsStore` | `GetStatusCountsAsync`, `GetSchemaInfoAsync` |
| `IOutboxMessageQuery` and `IOutboxPurgeStore` | `QueryAsync`, `PurgeAsync` |

`IOutboxTargetedLeaseStore` is a separate interface from `IOutboxLeaseStore`, so third-party stores keep compiling without it. `EnableImmediateDispatch` requires it and fails at composition with `LiteBusConfigurationException` when the registered store does not implement it.

## InMemory Behavior

- Register with `outbox.UseInMemoryStorage()` inside `AddOutbox`; combine it with in-process dispatch to test the full mediator loop. The call registers all outbox store roles on one singleton instance, and a second `UseInMemoryStorage` call on the same builder throws.
- The optional builder configures capacity, lease defaults, and `TimeProvider` for tests: `outbox.UseInMemoryStorage(o => o.UseTimeProvider(timeProvider))`. `InMemoryOutboxStoreOptions.Capacity` throws on append when capacity is exceeded unless the submission is idempotent; zero means unbounded. `DefaultLeaseDuration` defaults to one minute, must be positive, and is validated at construction. `UseOptions` replaces the store options.
- Targeted lease (`LeaseByIdAsync`, request `OutboxTargetedLeaseRequest`) applies the same side effects as `LeasePendingAsync` (owner, expiry, attempt count, lease generation) and stamps `LastAttemptedAt`. Identifiers that are unknown, already leased, published, or dead-lettered are skipped and not returned, and an empty identifier list returns an empty result.
- Targeted release (`ReleaseByIdAsync`, request `OutboxTargetedReleaseRequest`) returns one leased message to the processor, fenced by owner and lease generation: it sets `VisibleAfter`, decrements the attempt count, and returns the message to pending (or failed when it already carries an error).
- When `Now` is default, the store uses the configured time provider. A zero `LeaseDuration` falls back to `DefaultLeaseDuration`.
- The store keeps behavioral parity with the contract tests shared across backends. Leased and queried envelopes carry the recorded `Handler` value, so per-handler delivery works without a database.
- The store normalizes tenants: a null filter or lease tenant means no restriction, while an empty string matches only unscoped rows. Persist validates statuses up front and throws `InvalidOperationException` for non-terminal envelopes, matching relational adapters.
- Data is lost on process exit. Use the PostgreSQL, EF Core, or SQLite adapter for production durability.

## Concurrency Model

- All roles run under one process-wide lock, so claims and state transitions are atomic within the process.

## Observability

- The queue depth gauge is `litebus.outbox.queue.depth`, tagged with `litebus.outbox.status`. Processor counters carry no tags (`none`) apart from the state enum on the processor state gauge. Register them through `AddLiteBusOutboxMetrics()`; the instrument names are constants on `LiteBusOutboxTelemetry`.
- In-memory stores report synthetic schema info suitable for tests. There is no schema probe.

## Test Coverage

### `LiteBus.Storage.UnitTests`

- `OutboxStoreContractTests` runs the complete shared outbox contract suite against `InMemoryOutboxStore`, including targeted lease by identifier.
- `OutboxRetentionStoreContractTests` covers retention delete eligibility.
- `InMemoryOutboxStorageModuleTests` covers registering all store roles.
- `InMemoryOutboxStoreLeaseAvailabilityTests` covers leasing rows with null lease expiry.
- `InMemoryOutboxIdempotencyIndexTests` covers idempotency index removal on retention delete and clear.
- `InMemoryOutboxGetAllFilterTests` covers status and contract-name filtering through the test helper.

## Related Docs

- [Outbox](../../reliable-messaging/outbox.md)
- [storage.outbox.adapter.efcore](storage.outbox.adapter.efcore.md)
- [storage.outbox.adapter.postgresql](storage.outbox.adapter.postgresql.md)
