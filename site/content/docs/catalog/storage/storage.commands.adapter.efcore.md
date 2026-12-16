# Commands Entity Framework Core Adapter

- **ID**: `storage.commands.adapter.efcore`
- **Package**: `LiteBus.Commands.Storage.EntityFrameworkCore` (feature bridge)
- **Shared dependency**: `LiteBus.Storage.EntityFrameworkCore` (technology adapter)
- **Summary**: A scoped `EfCoreUnitOfWork<TContext>` commits the handler `DbContext` when a command mediation succeeds, and a singleton `EfCoreIdempotencyStore<TContext>` implements command idempotency claims on an EF Core entity.

## Interface Methods

| Interface | Methods used in adapter |
| --- | --- |
| `IUnitOfWork` | `CommitAsync` |
| `IIdempotencyStore` | `TryClaimAsync`, `CompleteAsync`, `ReleaseAsync` |

## Entity Framework Core Behavior

- Register the unit of work with `commands.UseEntityFrameworkCoreUnitOfWork<TContext>()` inside `AddCommands`, where `TContext` derives from `DbContext`. It registers `EfCoreUnitOfWork<TContext>` as the command unit of work; the context commits only when the mediation completed successfully and rolls back the opened transaction otherwise.
- Register the idempotency store with `commands.UseEntityFrameworkCoreIdempotencyStore<TContext>()`, where `TContext` derives from `DbContext` and implements `IIdempotencyDbContext`. The optional configuration action sets `EntityFrameworkCoreIdempotencyStoreOptions` (schema name, table name, and provider override); the table defaults to `litebus_idempotency_keys`.
- The application maps `IdempotencyRecordEntity` by calling the model configuration in `IdempotencyEntityFrameworkCoreModelExtensions` from `OnModelCreating` and owns its migrations. LiteBus runs no EF schema creation for this adapter.
- A new key reports `Granted` with a generated claim token. An applied key reports `AlreadyCompleted` with the stored payload when the fingerprint matches or either fingerprint is null, and `FingerprintMismatch` when both are non-null and differ. An unsettled key within `ClaimTimeout` reports `InFlight`.
- Completion marks the key applied with the recorded payload, but only while the entity still carries the caller token. Release deletes only unsettled claims still carrying the caller token.

## Concurrency Model

- Claim atomicity comes from the primary key on the idempotency key entity. Concurrent claims never both grant; the refused caller retries against the committed winner.
- The claim token fences settlement, so a completion or release after a takeover is a no-op. `ClaimTimeout` is five minutes by default and must be positive.

## Observability

- There is no diagnostic probe. The application owns migrations, so schema state is visible in the migration history rather than in a LiteBus check.

## Test Coverage

### `LiteBus.Storage.IntegrationTests` (`EntityFrameworkCore/Commands/`)

- `EfCoreIdempotencyStoreSqliteContractTests` inherits `IdempotencyStoreContractTests` against the EF Core SQLite provider.
- `EfCoreUnitOfWorkAndClassifierTests` covers unit-of-work commit behavior and constraint classification against SQLite.
- `EfCoreUnitOfWorkBoundaryTests` covers the unit-of-work boundary against PostgreSQL.

## Related Docs

- [In-Process Idempotency](../../concepts/idempotency.md)
- [storage.commands.adapter.sqlite](storage.commands.adapter.sqlite.md)
- [storage.commands.adapter.postgresql](storage.commands.adapter.postgresql.md)
- [storage.efcore.schema-ownership](storage.efcore.schema-ownership.md)
