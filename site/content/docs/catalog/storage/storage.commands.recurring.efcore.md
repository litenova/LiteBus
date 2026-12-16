# Commands Recurring Entity Framework Core Adapter

- **ID**: `storage.commands.recurring.efcore`
- **Package**: `LiteBus.Commands.Recurring.Storage.EntityFrameworkCore` (feature bridge)
- **Shared dependency**: `LiteBus.Storage.EntityFrameworkCore` (technology adapter)
- **Summary**: A singleton `EfCoreRecurringCommandLease<TContext>` implements recurring command single-flight leases on EF Core entities, and a singleton `EfCoreRecurringOccurrenceStore<TContext>` records occurrences on an EF Core entity.

## Interface Methods

| Interface | Methods used in adapter |
| --- | --- |
| `IRecurringCommandLease` | `TryAcquireAsync` returning `IRecurringCommandLeaseHandle` with `LeaseLost` |
| `IRecurringOccurrenceStore` | Recorded occurrence reads for catch-up decisions |

## Entity Framework Core Behavior

- Register with `commands.UseEntityFrameworkCoreRecurringLease<TContext>()` inside `AddCommands`, where `TContext` derives from `DbContext` and implements `IRecurringDbContext`. The optional configuration action sets `EntityFrameworkCoreRecurringLeaseOptions` (schema name, lease table name, and occurrence table name).
- The lease table defaults to `litebus_recurring_leases` (`RecurringLeaseEntity`) and the occurrence table defaults to `litebus_recurring_occurrences` (`RecurringOccurrenceEntity`). The application maps both entities by calling the model configuration in `RecurringEntityFrameworkCoreModelExtensions` from `OnModelCreating` and owns its migrations.
- Each acquisition is one conditional upsert. The row is inserted when absent, or taken over when expired. Only the winner receives a handle, so a racing holder skips the pass.
- The returned handle renews the row in the background every `RenewInterval` and deletes it on dispose, but only while this holder still owns it. A renewal that finds the lease taken or fails cancels the handle `LeaseLost` token. `LeaseDuration` defaults to 30 seconds and explicit non-positive durations are rejected when the module builds.
- Catch-up decisions read recorded occurrences from the occurrence store, which the same module registers.

## Concurrency Model

- Claim atomicity comes from the lease-name primary key plus the conditional upsert. Two concurrent acquisitions of one name grant exactly one.
- A holder whose process dies stops renewing, so its row becomes takeable once the lease duration lapses.

## Observability

- There is no diagnostic probe. The application owns migrations, so schema state is visible in the migration history rather than in a LiteBus check.

## Test Coverage

### `LiteBus.Storage.IntegrationTests` (`EntityFrameworkCore/Recurring/`)

- `EfCoreRecurringCommandLeaseSqliteContractTests` inherits `RecurringCommandLeaseContractTests` against the EF Core SQLite provider.
- `EfCoreRecurringOccurrenceStoreSqliteContractTests` inherits `RecurringOccurrenceStoreContractTests` against the EF Core SQLite provider.
- `EfCoreRecurringOptionsAndEdgeTests` covers options validation and edge cases.
- `EfCoreRecurringSqliteContentionAndInMemoryTests` covers contention on SQLite and the in-memory provider.

## Related Docs

- [Recurring Commands](../mediator/recurring-commands.md)
- [Recurring commands guide](../../integrations/recurring-commands.md)
- [storage.commands.recurring.postgresql](storage.commands.recurring.postgresql.md)
- [storage.commands.recurring.sqlite](storage.commands.recurring.sqlite.md)
- [storage.efcore.schema-ownership](storage.efcore.schema-ownership.md)
