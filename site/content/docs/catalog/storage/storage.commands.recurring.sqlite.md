# Commands Recurring SQLite Adapter

- **ID**: `storage.commands.recurring.sqlite`
- **Package**: `LiteBus.Commands.Recurring.Storage.Sqlite` (feature bridge)
- **Shared dependency**: `LiteBus.Storage.Sqlite` (technology adapter)
- **Summary**: A singleton `SqliteRecurringCommandLease` implements recurring command single-flight leases as renewable rows in `litebus_recurring_leases`, and a singleton `SqliteRecurringOccurrenceStore` records occurrences in `litebus_recurring_occurrences`.

## Interface Methods

| Interface | Methods used in adapter |
| --- | --- |
| `IRecurringCommandLease` | `TryAcquireAsync` returning `IRecurringCommandLeaseHandle` with `LeaseLost` |
| `IRecurringOccurrenceStore` | Recorded occurrence reads for catch-up decisions |

## SQLite Behavior

- Register with `commands.UseSqliteRecurringLease(...)` inside `AddCommands`. The overloads take no arguments (shared defaults), a connection string, a connection factory, or a `SqliteRecurringLeaseModuleBuilder` configuration action.
- The builder selects the connection with `UseConnectionString(...)`, `UseConnectionFactory(SqliteConnectionFactory)`, or `UseExistingConnection(...)`, replaces store options with `UseOptions(SqliteRecurringLeaseOptions)`, and leaves schema creation to migrations with `DisableSchemaInitialization()`. Without its own connection, the module builds from the shared defaults registered by `UseSqliteDefaults(...)`.
- The lease table is configurable through `SqliteRecurringLeaseOptions.TableName` and defaults to `litebus_recurring_leases`. The occurrence table is configurable through `OccurrenceTableName` and defaults to `litebus_recurring_occurrences`. Both schemas use version 1.
- Each acquisition is one upsert inside the SQLite write transaction. The row is inserted when absent, or taken over when expired. The statement returns a row only to the winner, so a racing holder gets no handle and the loop skips the pass.
- The returned handle renews the row in the background every `RenewInterval` and deletes it on dispose, but only while this holder still owns it. A renewal that finds the lease taken or fails cancels the handle `LeaseLost` token. `LeaseDuration` defaults to 30 seconds.
- Catch-up decisions read recorded occurrences from the occurrence store, which the same module registers as a singleton with its own schema initializer.

## Concurrency Model

- Claim atomicity comes from the lease-name primary key plus the conditional upsert inside one write transaction. Two concurrent acquisitions of one name grant exactly one.
- A holder whose process dies stops renewing, so its row becomes takeable once the lease duration lapses.

## Observability

- The lease schema probe is `commands.recurring.sqlite.schema` (`SqliteRecurringLeaseSchemaDiagnosticCheck.CheckName`).
- The occurrence schema probe is `commands.recurring.sqlite.occurrences` (`SqliteRecurringOccurrenceSchemaDiagnosticCheck.CheckName`).

## Test Coverage

### `LiteBus.Storage.IntegrationTests` (`Sqlite/Recurring/`)

- `SqliteRecurringCommandLeaseContractTests` inherits `RecurringCommandLeaseContractTests` and covers held names, racing holders granting exactly one, takeover after expiry, and renewal.
- `SqliteRecurringOccurrenceStoreContractTests` inherits `RecurringOccurrenceStoreContractTests` and covers recorded occurrence reads.
- `SqliteRecurringWalConcurrencyTests` covers concurrent lease holders under WAL journal mode.
- `SqliteRecurringOptionsAndBuilderTests` covers options validation and builder registration.

## Related Docs

- [Recurring Commands](../mediator/recurring-commands.md)
- [Recurring commands guide](../../integrations/recurring-commands.md)
- [storage.commands.recurring.postgresql](storage.commands.recurring.postgresql.md)
- [storage.commands.recurring.efcore](storage.commands.recurring.efcore.md)
- [storage.sqlite.shared-infra](storage.sqlite.shared-infra.md)
