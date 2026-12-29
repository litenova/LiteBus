# SQLite Storage

SQLite storage keeps LiteBus durable state in one local database file with no database server to run. You register one shared connection factory for the inbox, outbox, saga, command, recurring, and audit stores that your host uses. Each store then owns its own tables in that file and leases or appends from those tables on its own connections.

Prerequisites: [Durable Inbox](../../durable-messaging/inbox.md), [Transactional Outbox](../../durable-messaging/outbox.md), and [Auditing](../../policies/auditing.md).

## Why and When to Use

Choose SQLite storage for a single-host order service, a fulfillment terminal, an embedded device, or a test host where one process owns the database file. The file travels with the application, needs no server account or network rule, and survives a restart with inbox rows, outbox rows, saga state, idempotency keys, recurring leases, and audit records intact.

Do not choose SQLite storage when several hosts must lease from one store, when writers on different machines must coordinate through the same rows, or when write volume makes one writer the bottleneck for the whole service. A database file on shared storage does not turn SQLite into a multi-host store. Use [PostgreSQL Storage](postgresql.md) for that shape.

## Packages

Reference the shared package with the packages for the stores you compose. Each package builds on `LiteBus.Storage.Sqlite`, which owns connections, pragmas, schema versioning, and the ambient transaction provider.

| Package | Store | Entry point |
| --- | --- | --- |
| `LiteBus.Inbox.Storage.Sqlite` | `SqliteInboxStore` | `inbox.UseSqliteStorage(...)` |
| `LiteBus.Outbox.Storage.Sqlite` | `SqliteOutboxStore` | `outbox.UseSqliteStorage(...)` |
| `LiteBus.Saga.Storage.Sqlite` | `SqliteSagaStore` | `saga.UseSqliteStorage(...)` |
| `LiteBus.Commands.Storage.Sqlite` | `SqliteUnitOfWork`, `SqliteIdempotencyStore` | `commands.UseSqliteUnitOfWork(...)` |
| `LiteBus.Commands.Recurring.Storage.Sqlite` | `SqliteRecurringCommandLease`, occurrence store | `commands.UseSqliteRecurringLease(...)` |
| `LiteBus.Auditing.Storage.Sqlite` | `SqliteAuditTrail<TDocument>`, `SqliteAuditChainStore<TDocument>` | `auditing.UseSqliteStore(...)` |

## Shared Connection with UseSqliteDefaults

Register shared defaults once at the root builder, before the axes that use them. `UseSqliteDefaults` builds one `SqliteConnectionFactory` that every bridge without its own connection reads. A bridge with its own `UseConnectionFactory`, `UseConnectionString`, `UseConnection`, or `UseConnectionOptions` call keeps its own factory and ignores the shared one for that store.

The shared builder also carries two policies. `DisableSchemaInitialization()` stops every bridge that did not opt in on its own builder from registering schema startup work. `UseAmbientTransactionMode(...)` names the mode a bridge adopts when it calls `EnableAmbientTransactionProvider()` without naming a mode.

```csharp
var connectionString = "Data Source=orders.db";

services.AddLiteBus(builder =>
{
    builder.UseSqliteDefaults(connectionString);
    builder.AddMessaging(_ => { });
    builder.AddCommands(commands =>
    {
        commands.RegisterFromAssembly(typeof(ApplyPaymentCommand).Assembly);
        commands.EnableIdempotency();
        commands.UseSqliteUnitOfWork();
        commands.UseSqliteIdempotencyStore(sqlite => sqlite.EnableAmbientTransactionProvider());
        commands.UseSqliteRecurringLease();
    });
    builder.AddInbox(inbox =>
    {
        inbox.Contracts.Register<ShipOrderCommand>("orders.commands.ship", 1);
        inbox.UseSqliteStorage(sqlite => sqlite.EnableAmbientTransactionProvider());
        inbox.UseInProcessDispatch();
        inbox.EnableInboxProcessor();
        inbox.EnableSaga(saga =>
        {
            saga.DefineState<OrderSagaState>("order-workflow");
            saga.MapContract("orders.saga.advance", "order-workflow");
            saga.StartsWith<AdvanceOrderSagaCommand>("order-workflow", command => command.OrderId);
            saga.UseSqliteStorage(sqlite => sqlite.EnableAmbientTransactionProvider());
        });
    });
    builder.AddOutbox(outbox =>
    {
        outbox.Contracts.Register<OrderSubmitted>("orders.events.submitted", 1);
        outbox.UseSqliteStorage(sqlite => sqlite.EnableAmbientTransactionProvider());
        outbox.UseInProcessDispatch();
        outbox.EnableOutboxProcessor();
    });
    builder.AddAuditing(auditing => auditing
        .Capture(AuditCapture.WithChange())
        .UseSqliteStore(sqlite => sqlite.UseOptions(new SqliteAuditStoreOptions { EnableAppendOnlyTriggers = true }))
        .UseHashChain(chain => chain.CheckpointWhen(CheckpointPolicies.EveryRecords(100))));
});
```

In this composition the command unit of work, the idempotency store, the recurring lease, the inbox, the outbox, the saga, and the audit store all read the shared factory, because none of their builder actions sets a connection of its own. Call `UseConnectionString(connectionString)` on an individual builder instead when one store needs a different file from the rest.

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| Shared defaults or per-store connection | Required | Composition fails and names the missing SQLite connection |
| Inbox or outbox processor | Required for dispatch | Accepted or enqueued rows stay in their tables unprocessed |
| `EnableAmbientTransactionProvider()` | Optional | Writes commit on separate connections with no shared rollback |
| Schema creation or migration script | Required before first lease | Startup or first claim fails on a missing table |

## WAL Mode and Pragma Defaults

Every connection a `SqliteConnectionFactory` opens applies `SqlitePragmaOptions`. The defaults favor a local order database that readers and one writer share at the same time.

| Setting | Default | Effect |
| --- | --- | --- |
| `JournalMode` | `SqliteJournalMode.Wal` | Concurrent readers beside one writer |
| `SynchronousMode` | `SqliteSynchronousMode.Normal` | Durable commits with WAL checkpoints |
| `BusyTimeoutMs` | `15000` | Wait up to 15 seconds for a busy writer |
| `ForeignKeys` | `true` | Enforce foreign keys on the connection |
| `EnableInProcessWriteGate` | `true` | Serialize `BEGIN IMMEDIATE` per database in this process |
| `MaxRetryAttempts` | `6` | Retry `SQLITE_BUSY` and `SQLITE_LOCKED` faults |

WAL mode writes new commits to the `-wal` file and lets readers keep reading the last checkpointed state while a writer commits. Keep the database file and its `-wal` and `-shm` companions together while the host runs, and keep the file on local storage. The in-process write gate serializes writers inside one host process before they open `BEGIN IMMEDIATE`. Busy timeout and retry handle contention between connections and processes on the same file. None of these settings coordinate hosts on different machines.

Pass different pragmas per store when a store needs them, for example a `SqlitePragmaOptions` on `UseConnectionString(connectionString, pragmaOptions)` or on the shared defaults builder. A bridge that builds its own factory from those pragmas does not inherit the shared factory pragmas.

## Ambient Transactions with ISqliteTransactionProvider

`SqliteUnitOfWork` implements `ISqliteTransactionProvider` in the mediation scope. It opens one connection with `BEGIN IMMEDIATE` and exposes that connection and transaction to the SQLite bridges. When a bridge registers with `EnableAmbientTransactionProvider()`, its scoped transactional writer joins that transaction instead of committing on its own connection.

With the ambient provider active, a payment command handler that enqueues `PaymentApplied` through the transactional outbox, accepts a saga state change through the transactional saga store, and stages an audit record commits all four writes together or none of them. Without an active transaction, the mode decides the outcome.

| Mode | Value | Behavior |
| --- | --- | --- |
| `RequireActiveTransaction` | `0` (default) | Throws when no ambient transaction is active |
| `AllowImmediateCommit` | `1` | Falls back to the auto-commit store |

`RequireActiveTransaction` is the default ambient mode, including the mode the shared defaults builder carries. Name `AllowImmediateCommit` only for tests or hosts that accept separate commits. Register a scoped `ISqliteTransactionProvider` of your own when the caller owns the transaction through ADO.NET, Dapper, or an EF Core `DbContext` on `Database.GetDbConnection()`, and the bridges enlist on the connection and transaction it returns from `TryGetCurrent`.

## Inbox and Outbox Stores

`SqliteInboxStore` persists accepted inbox messages at schema version 1 in `litebus_inbox_messages`. `SqliteOutboxStore` persists queued outbox messages at schema version 1 in `litebus_outbox_messages`. Both stores share the schema version metadata table `litebus_schema_versions`. Pass store options with `UseOptions(SqliteInboxStoreOptions)` or `UseOptions(SqliteOutboxStoreOptions)` on the module builder.

| Option | Default | Notes |
| --- | --- | --- |
| `TableName` | Store table name | Inbox or outbox messages table |
| `TerminalRetention` | `null` | Retention for terminal rows at purge |
| `EnsureSchemaCreationOnStartup` | `true` | Create or upgrade the table at startup |
| `ValidateSchemaCreationOnStartup` | `true` | Validate the table at startup |
| `ValidateIndexesOnStartup` | `true` | Verify required indexes during validation |
| `UseWorkSignal` | `true` | Inbox only: wake the processor on accept |

Both stores default to validation at startup, including validate-only startup when creation is disabled. A drifted table therefore fails host startup before a processor leases work against the wrong shape. The `inbox.sqlite.schema` and `outbox.sqlite.schema` diagnostic probes report whether each table matches schema version 1.

Transactional accept and enqueue join a caller transaction through the participants the ambient provider enables. See [Transactional Writes](../../durable-messaging/transactional-writes.md) for the contract those participants implement.

## Command Idempotency, Unit of Work, and Recurring Leases

`UseSqliteUnitOfWork` registers `SqliteUnitOfWork` as the command unit of work and exposes it as `ISqliteTransactionProvider` in the mediation scope. `UseSqliteIdempotencyStore` registers `SqliteIdempotencyStore` as a child module of the command module, so the store exists only inside `AddCommands`. Register your own `IIdempotencyStore` instead of adding this module when another store already serves the composition.

A claim inserts the key with its fingerprint and lets the primary key refuse a duplicate. A granted claim carries a token fenced into the row, and completion or release lands only while the row still carries that token. A repeat with a matching fingerprint replays the stored payload. A repeat with a different fingerprint on both sides reports a mismatch. A repeat against a claim still waiting to settle reports in-flight, and the pipeline refuses the delivery with `idempotency.in-flight` so the caller retries after the first delivery settles. An unsettled claim blocks its key until `ClaimTimeout` passes, five minutes by default, and the next claimant then takes it over with a new token.

`SqliteIdempotencyStoreOptions.ValidateSchemaCreationOnStartup` defaults to `false`, while `SqliteInboxStoreOptions`, `SqliteOutboxStoreOptions`, and `SqliteAuditStoreOptions` default to `true`. The idempotency store is a leaf store inside the command axis, and `EnsureSchemaCreationOnStartup` defaults to `true` and creates or upgrades its table at startup, so a second validation pass adds a startup failure surface without adding a check the creation step did not already perform. The inbox, outbox, and audit stores validate by default because a processor or the chain linker reads their tables continuously, and a drifted schema there would otherwise surface as repeated lease or append failures after startup. Set `ValidateSchemaCreationOnStartup` to `true` on the idempotency options when a migration pipeline owns the table through `DisableSchemaInitialization()` and you want validate-only startup to fail fast on drift. The saga and recurring lease options follow the leaf pattern and also default validation to `false`.

Each idempotency call runs on its own connection unless the ambient provider is enabled, so the claim is not atomic with the change the handler applies. A crash between the claim commit and the handler commit leaves the key claimed for work that never happened. Enable the ambient provider and run the claim inside the command unit of work transaction when the handler change must commit with the claim.

For recurring commands, `UseSqliteRecurringLease()` registers the lease and occurrence child module inside `AddCommands`, with the parameterless overload reading the shared defaults or a factory already in dependency injection. `SqliteRecurringLeaseOptions` defaults `LeaseDuration` to 30 seconds, renews every third of the lease duration when `RenewInterval` is `null`, and stores rows in `litebus_recurring_leases` and `litebus_recurring_occurrences`. Keep the renewal interval well below the lease duration so a slow renewal cannot let another instance take the lease while a pass still runs. See [Recurring Commands](../../policies/recurring-commands.md) for pass registration and options.

## Saga Store

`SqliteSagaStore` persists one row per saga instance in `litebus_sagas` at schema version 2. The store applies optimistic concurrency on the row version, and a stale write fails with `SagaConcurrencyException`. `SqliteSagaStoreOptions` defaults `EnsureSchemaCreationOnStartup` to `true` and `ValidateSchemaCreationOnStartup` to `false`, following the leaf store pattern from the idempotency store.

Call `EnableAmbientTransactionProvider()` on `SqliteSagaModuleBuilder` to register `SqliteTransactionalSagaStore` as the scoped store, so saga writes join the active `ISqliteTransactionProvider` transaction. The singleton store the processor hook resolves stays unchanged. See [Sagas](../../durable-messaging/sagas.md) for correlation, state registration, and completion semantics.

## Audit Store and Chain Defaults

`LiteBus.Auditing.Storage.Sqlite` stores audit records as SQLite rows at schema version 1 across three tables. `SqliteAuditTrail<TDocument>` stages a record for a successful mediation in the ambient SQLite transaction when one is registered, and `SqliteAuditChainStore<TDocument>` implements the chain store port. Register one audit store per composition, because a second audit store throws `LiteBusConfigurationException`.

| Option | Default | Notes |
| --- | --- | --- |
| `TableName` | `litebus_audit_records` | Staged and linked records |
| `HeadsTableName` | `litebus_audit_heads` | One head row per segment |
| `CheckpointsTableName` | `litebus_audit_checkpoints` | Checkpoints with publish state |
| `EnsureSchemaCreationOnStartup` | `true` | Create the three tables at startup |
| `ValidateSchemaCreationOnStartup` | `true` | Validate the tables at startup |
| `EnableAppendOnlyTriggers` | `false` | Reject updates and deletes at the engine |

With `UseHashChain`, the chain stores `SqliteAuditRecord` documents through `SqliteAuditRecordMapper`, canonicalized by `SqliteAuditRecordCanonicalizer` and hashed with the `sha256-v2` scheme. `SqliteAuditRecordSegmenter` assigns each record to a segment named `{category}/{year}/{tenant}` when the record carries a tenant, and to `{category}/{year}` when it does not. A record without a category lands in the `uncategorized` segment for its year. Segments open without a genesis document, and the segment metadata carries the tenant with `category` and `year` attributes so listing, expiry, and erasure select segments without parsing keys. Records written before tenant segments existed stay under their old `{category}/{year}` key, so verify, list, and expire both segment forms during a transition.

A head row per segment serializes hash-chained appends and carries the last sequence number and hash with the conditional-write version. Resolve `IAuditChain` to verify segments with `VerifyAsync` and `VerifyFromAsync`, cut a checkpoint now with `CutCheckpointAsync`, list segments with `ListSegmentsAsync`, and delete with `ExpireSegmentAsync` and `EraseAsync`. Leave `EnableAppendOnlyTriggers` at `false` when retention expiry or segment erasure must delete rows, because the triggers reject updates to linked rows and deletes on the records table. See [Hash-Chained Audit Storage](../../policies/audit-hash-chain.md) for capture, linking, checkpoints, and custom documents.

Success audit records share the ambient transaction and roll back with it. Without a registered transaction provider, each record commits on its own connection, and composition reports the effective capture it selected.

## Schema Ownership

Every SQLite module creates its tables at host startup by default. Call `DisableSchemaInitialization()` on the module builder, or on the shared defaults builder inside `UseSqliteDefaults(...)`, when a migration pipeline owns the tables. Render the same script with the schema type for the store, apply it with that type `EnsureAsync`, and check an existing table with `ValidateAsync`, for example `SqliteInboxSchema.GetCreateScript(options)` and `SqliteOutboxSchema.GetCreateScript(options)`.

| Probe | Store |
| --- | --- |
| `inbox.sqlite.schema` | Inbox messages |
| `outbox.sqlite.schema` | Outbox messages |
| `commands.idempotency.sqlite.schema` | Idempotency keys |
| `commands.recurring.sqlite.schema` | Recurring leases |
| `commands.recurring.sqlite.occurrences` | Recurring occurrences |
| `saga.sqlite.schema` | Saga instances |
| `auditing.sqlite.schema` | Audit records, heads, and checkpoints |

## Concurrency Limits

SQLite allows one writer at a time for the whole database file. WAL mode keeps readers running beside that writer, and the in-process write gate plus busy timeout and retry keep writers in one host from colliding on every statement. The cost lands on write throughput: inbox accepts, outbox leases, idempotency claims, saga saves, recurring lease renewals, and audit appends against one file serialize against each other, and hash-chained appends serialize again per segment head inside the audit store.

Plan for a single-host order service at command volume, not for thousands of staged audit records per second into one segment and not for several application instances leasing from one file. Move the shared file to [PostgreSQL Storage](postgresql.md) when hosts multiply or writer contention starts to dominate command latency.

## Next

- [PostgreSQL Storage](postgresql.md) covers the multi-host store for the same inbox, outbox, saga, and audit contracts.
- [Transactional Writes](../../durable-messaging/transactional-writes.md) covers the ambient transaction contracts the SQLite participants implement.
- [Hash-Chained Audit Storage](../../policies/audit-hash-chain.md) covers segments, checkpoints, and verification over the SQLite audit tables.
- [Options and Defaults Reference](../../operations/defaults.md) lists the SQLite builders and their defaults together.
