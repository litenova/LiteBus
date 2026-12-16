# Commands SQLite Adapter

- **ID**: `storage.commands.adapter.sqlite`
- **Package**: `LiteBus.Commands.Storage.Sqlite` (feature bridge)
- **Shared dependency**: `LiteBus.Storage.Sqlite` (technology adapter)
- **Summary**: A scoped `SqliteUnitOfWork` commits the handler SQLite transaction, and a singleton `SqliteIdempotencyStore` implements command idempotency claims on the native SQLite `litebus_idempotency_keys` table.

## Interface Methods

| Interface | Methods used in adapter |
| --- | --- |
| `IUnitOfWork` | `CommitAsync` |
| `IIdempotencyStore` | `TryClaimAsync`, `CompleteAsync`, `ReleaseAsync` |

## SQLite Behavior

- Register the unit of work with `commands.UseSqliteUnitOfWork(...)` and the idempotency store with `commands.UseSqliteIdempotencyStore(...)` inside `AddCommands`. The unit-of-work overloads take no arguments (shared defaults), a connection string, a connection factory, or a `SqliteUnitOfWorkModuleBuilder` configuration action. The idempotency overloads take a connection string or a configuration action.
- The idempotency builder (`SqliteIdempotencyModuleBuilder`) selects the connection with `UseConnectionString(...)`, `UseConnectionFactory(SqliteConnectionFactory)`, `UseConnectionOptions(SqliteConnectionOptions)`, or `UseExistingConnection(...)`, replaces store options with `UseOptions(SqliteIdempotencyStoreOptions)`, leaves schema creation to migrations with `DisableSchemaInitialization()`, and joins the ambient transaction with `EnableAmbientTransactionProvider()`. Without its own connection, the module builds from the shared defaults registered by `UseSqliteDefaults(...)`.
- The table is configurable through `SqliteIdempotencyStoreOptions.TableName` and defaults to `litebus_idempotency_keys`. The schema uses version 1 (`SqliteIdempotencySchema.CurrentSchemaVersion`).
- `SqliteIdempotencyStore` implements `ISeparatelyCommittedIdempotencyStore`: claim, complete, and release run on the store's own connections unless the ambient transaction provider is enabled, in which case `SqliteTransactionalIdempotencyStore` enlists in the ambient SQLite transaction when its database key matches.
- A new key reports `Granted` with a generated claim token. An applied key reports `AlreadyCompleted` with the stored payload when the fingerprint matches or either fingerprint is null, and `FingerprintMismatch` when both are non-null and differ. An unsettled key within `ClaimTimeout` reports `InFlight`.
- Completion marks the key applied with the recorded payload, but only while the row still carries the caller token. Release deletes only unsettled claims still carrying the caller token.

## Concurrency Model

- Claim atomicity comes from the primary key on the idempotency key inside the SQLite write transaction. Concurrent claims never both grant; the refused caller is answered `InFlight` once the winner commits.
- The claim token fences settlement, so a completion or release after a takeover is a no-op. `ClaimTimeout` is five minutes by default and must be positive.

## Observability

- The schema probe is `commands.idempotency.sqlite.schema` (`SqliteIdempotencySchemaDiagnosticCheck.CheckName`).

## Test Coverage

### `LiteBus.Storage.IntegrationTests` (`Sqlite/Commands/`)

- `SqliteIdempotencyStoreContractTests` covers claim, replay with the stored payload, fingerprint mismatch, in-flight answers, takeover after the timeout, late settle after takeover, release freeing only unsettled claims, and concurrent claims granting exactly one.

## Related Docs

- [In-Process Idempotency](../../concepts/idempotency.md)
- [storage.commands.adapter.postgresql](storage.commands.adapter.postgresql.md)
- [storage.commands.adapter.efcore](storage.commands.adapter.efcore.md)
- [storage.sqlite.shared-infra](storage.sqlite.shared-infra.md)
