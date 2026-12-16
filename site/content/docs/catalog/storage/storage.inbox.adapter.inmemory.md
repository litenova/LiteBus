# Inbox InMemory Adapter

- **ID**: `storage.inbox.adapter.inmemory`
- **Package**: `LiteBus.Inbox.Storage.InMemory` (feature bridge)
- **Shared dependency**: None. The store is in-process and has no external database dependency.
- **Summary**: A thread-safe in-process `InMemoryInboxStore` implements all inbox store roles with locking semantics aligned to the relational contract tests, for unit tests, samples, and local development.

## Interface Methods

| Interface | Methods used in adapter |
| --- | --- |
| `IInboxStore` | `AddAsync`, `AddBatchAsync` |
| `IInboxLeaseStore` | `LeasePendingAsync`, `RenewLeaseAsync`, `ReleaseLeaseAsync` (via `ILeaseRenewable`) |
| `IInboxStateWriter` | `PersistAsync` |
| `IInboxDeadLetterStore` | `RequeueAsync` |
| `IInboxRetentionStore` | `DeleteCompletedOlderThanAsync` |
| `IInboxDiagnosticsStore` | `GetStatusCountsAsync`, `GetSchemaInfoAsync` |
| `IInboxMessageQuery` and `IInboxPurgeStore` | `QueryAsync`, `PurgeAsync` |

## InMemory Behavior

- Register with `inbox.UseInMemoryStorage()` inside `AddInbox`. The call registers all inbox store roles on one singleton instance, and a second `UseInMemoryStorage` call on the same builder throws.
- The optional builder configures capacity, lease defaults, and `TimeProvider` for tests: `inbox.UseInMemoryStorage(o => o.UseTimeProvider(timeProvider))`. There is no schema management, NOTIFY wake-up, or transactional binding to a real database.
- `InMemoryInboxStoreOptions.Capacity` throws on append when capacity is exceeded unless the submission is idempotent; zero means unbounded. `DefaultLeaseDuration` is one minute by default, must be positive (validated at construction), and lease calls with a zero duration throw `ArgumentOutOfRangeException`. `UseOptions` replaces the store options.
- Contract behavior matches relational stores per `InboxStoreContractTests`, including tenant normalization: a null tenant filter leaves query, purge, and lease unrestricted, while an empty tenant filter matches only unscoped rows. `PersistAsync` accepts only `Completed`, `Failed`, and `DeadLettered` envelopes and throws `InvalidOperationException` for other statuses, matching the relational stores.
- A process restart clears all data. The adapter is non-durable by design and offers no cross-process visibility; swap to the PostgreSQL, EF Core, or SQLite adapter for production.

## Concurrency Model

- All roles run under one process-wide lock, so claims and state transitions are atomic within the process.

## Observability

- The queue depth gauge is `litebus.inbox.queue.depth`, tagged with `litebus.inbox.status`. Processor counters and the processor state gauge carry no tags (`none`) apart from the state enum on the gauge. Register through `AddLiteBusInboxMetrics()`; the constants live on `LiteBusInboxTelemetry`.
- In-memory stores report synthetic schema info suitable for tests. There is no schema probe.

## Test Coverage

### `LiteBus.Storage.UnitTests`

- `InboxStoreContractTests` runs the full shared inbox contract suite against `InMemoryInboxStore`.
- `InboxRetentionStoreContractTests` covers retention delete eligibility.
- `InMemoryInboxStorageModuleTests` covers registering all store roles, custom `TimeProvider` registration, and throwing on a second call.
- `InMemoryInboxStoreOptionsTests` covers capacity limits, zero lease duration rejection, and time-provider lease expiry.
- `InMemoryInboxGetAllFilterTests` covers status and contract-name filtering through the test helper.

## Related Docs

- [Reliable Messaging](../../reliable-messaging/README.md)
- [storage.inbox.adapter.efcore](storage.inbox.adapter.efcore.md)
- [storage.inbox.adapter.postgresql](storage.inbox.adapter.postgresql.md)
