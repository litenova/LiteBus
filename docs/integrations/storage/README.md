# Storage Adapters

LiteBus storage adapters persist inbox, outbox, saga, and policy state for one or many hosts. Each adapter implements the same store contracts, so the axis code stays unchanged when you change the database. This page maps every axis to every store and states who owns the schema.

Prerequisites: [Integrations](../README.md) and [Durable Messaging](../../durable-messaging/README.md).

## Why and When to Use

Pick a store for the hosting shape and the transaction boundary you need. Several order hosts accepting payments at once need row leases that survive a host crash, and a desktop fulfillment tool needs a local file with no database server. Use a durable store when a restart must not lose or repeat work, and use InMemory only when losing state on restart is acceptable, such as in tests. Do not mix two stores for one axis in one composition; register one store per axis and change it at composition when the deployment changes.

## Axis-by-Store Support

The complete matrix is split into two tables so each table stays readable. A dash means no shipped package or built-in module serves that axis on that store.

| Axis | PostgreSQL (direct Npgsql) | Entity Framework Core | SQLite (direct) |
| --- | --- | --- | --- |
| Inbox | Yes: `LiteBus.Inbox.Storage.PostgreSql` | Yes: `LiteBus.Inbox.Storage.EntityFrameworkCore` | Yes: `LiteBus.Inbox.Storage.Sqlite` |
| Outbox | Yes: `LiteBus.Outbox.Storage.PostgreSql` | Yes: `LiteBus.Outbox.Storage.EntityFrameworkCore` | Yes: `LiteBus.Outbox.Storage.Sqlite` |
| Saga | Yes: `LiteBus.Saga.Storage.PostgreSql` | Yes: `LiteBus.Saga.Storage.EntityFrameworkCore` | Yes: `LiteBus.Saga.Storage.Sqlite` |
| Command Idempotency | Yes: `LiteBus.Commands.Storage.PostgreSql` | Yes: `LiteBus.Commands.Storage.EntityFrameworkCore` | Yes: `LiteBus.Commands.Storage.Sqlite` |
| Recurring Lease | Yes: `LiteBus.Commands.Recurring.Storage.PostgreSql` | Yes: `LiteBus.Commands.Recurring.Storage.EntityFrameworkCore` | Yes: `LiteBus.Commands.Recurring.Storage.Sqlite` |
| Auditing | Yes: `LiteBus.Auditing.Storage.PostgreSql` | Yes: `LiteBus.Auditing.Storage.EntityFrameworkCore` | Yes: `LiteBus.Auditing.Storage.Sqlite` |
| Projections | -- (use Marten or EF Core) | Yes: `LiteBus.Projections.Storage.EntityFrameworkCore` | -- |

| Axis | Marten | InMemory | Notes |
| --- | --- | --- | --- |
| Inbox | -- | Yes: `LiteBus.Inbox.Storage.InMemory` | -- |
| Outbox | Yes: `LiteBus.Outbox.Storage.Marten` | Yes: `LiteBus.Outbox.Storage.InMemory` | -- |
| Saga | Yes: `LiteBus.Saga.Storage.Marten` | Yes: built into `LiteBus.Saga` | -- |
| Command Idempotency | Yes: `LiteBus.Commands.Storage.Marten` | -- | `EnableIdempotency` requires an `IIdempotencyStore` |
| Recurring Lease | -- | Fallback occurrence store | Durable lease needs PostgreSQL, EF Core, or SQLite |
| Auditing | Yes: `LiteBus.Auditing.Storage.Marten` | Yes: `UseInMemoryStore` | -- |
| Projections | Yes: `LiteBus.Projections.Storage.Marten` | Yes: built into `LiteBus.Projections` | -- |

Entity Framework Core is the only store family with a package for every axis. PostgreSQL serves every axis except Projections, where Marten on PostgreSQL is the PostgreSQL-backed option. SQLite serves every axis except Projections and serializes writers, so it fits single-host deployments.

## Who Owns the Schema

Every adapter follows one of four ownership models. The model decides who creates tables, who upgrades them, and what validation runs at startup.

| Store | Who creates tables | Who validates at startup | Upgrade path |
| --- | --- | --- | --- |
| PostgreSQL (direct) | LiteBus scripts, host startup, or your migrations | `ValidateAsync` on each store schema | Shipped `upgrade.sql` per version step |
| Entity Framework Core | Your EF migrations | Your migration state; no LiteBus DDL runs | New EF migration from the current model |
| SQLite (direct) | LiteBus at host startup, or your migrations | Schema probe and startup validation options | Recreate or scripted migration per store |
| Marten | Marten schema management | Marten schema checks | Marten patching and migrations |
| InMemory | Nobody | Nobody | None; state resets on restart |

PostgreSQL and SQLite stores share one validation model. Startup creation and startup validation are separate options (`EnsureSchemaCreationOnStartup` and `ValidateSchemaCreationOnStartup`): with creation off and validation on, the host fails fast when a table is missing or drifted instead of creating it. A validation failure is a deployment fault, not a user refusal, and startup stops with the drift details in the exception or probe result. EF Core stores run no DDL and no schema initializer; your migrations are the validation.

## Leasing and Transactions

Adapters differ in how processors claim rows and in which transaction a write joins.

- PostgreSQL stages run on row leases with a fencing generation, and transactional writers join an ambient `IPostgreSqlTransactionProvider` transaction when the application registers one.
- EF Core stores lease with provider skip-locked SQL and join your `DbContext` transaction through `ITransactionalInbox<TContext>`, `ITransactionalOutbox<TContext>`, or the outbox save-changes interceptor.
- SQLite claims serialize through the database because SQLite allows one writer at a time; throughput above that limit needs PostgreSQL, SQL Server, or MySQL through EF Core.
- Marten stores write through Marten sessions, so outbox rows, saga state, and idempotency keys commit with the document session you configure.
- InMemory stores lease in process memory. A second host sees nothing, and a restart drops every row.

## Choosing a Store

Match the store to the deployment, not to the axis. The axis code and contracts stay the same across every row below.

| Deployment | Store | Reason |
| --- | --- | --- |
| Many order hosts, shared database | PostgreSQL (direct) or EF Core on PostgreSQL | Leases and fencing across hosts |
| App already owns a `DbContext` | Entity Framework Core | One transaction for business rows and LiteBus rows |
| Single host, local file | SQLite (direct) or EF Core on SQLite | No database server to operate |
| Marten document store already in use | Marten | Outbox, saga, and audit in the same sessions |
| Tests and local runs | InMemory | No server; state resets between runs |

## Next

- [PostgreSQL Storage](postgresql.md) -- shared data source, schema ownership, and validation for the direct Npgsql stores.
- [Entity Framework Core Storage](ef-core.md) -- model configuration, the save-changes interceptor, and provider limits.
- [SQLite Storage](sqlite.md) -- single-host file storage and its writer limits.
- [Marten Storage](marten.md) -- Marten-backed outbox, saga, idempotency, audit, and projections.
