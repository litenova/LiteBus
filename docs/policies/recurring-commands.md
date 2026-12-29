# Recurring Commands

A recurring command sends one command on a fixed interval for the life of the host. You register the command once on the command builder, and the loop sends it on an interval or on schedule occurrences until the host stops.

Prerequisites: [Commands](../mediation/commands.md) and [Execution Context and Identity](../mediation/execution-context.md).

## Why and When to Use

Some work has no inbound trigger. Reminders fall due, carts go stale, expired holds need sweeping, and each tenant's day needs closing whether or not anyone sends a message. A recurring command runs that work on a timer with the same handler pipeline, guards, and unit of work as a caller-sent command, so you register a handler instead of writing a hosted service loop by hand.

You choose a recurring command when the trigger is time. Do not choose one for work driven by incoming messages, because the durable inbox and outbox already lease, fence, and retry that work per message. Do not hand-write a timer loop when a registration covers the case, because the loop owns pacing, backlog draining, lease loss, and failure backoff. The loop runs on every host instance by default, so a pass either tolerates concurrent execution across replicas or opts into a single-flight lease, as described under running on several replicas below.

The core package is `LiteBus.Commands.Recurring`. Cron schedules live in the opt-in package `LiteBus.Commands.Recurring.Schedules.Cron`, and single-flight leases with durable occurrence storage live in `LiteBus.Commands.Recurring.Storage.PostgreSql`, `LiteBus.Commands.Recurring.Storage.Sqlite`, and `LiteBus.Commands.Recurring.Storage.EntityFrameworkCore`.

## Send One Command on an Interval

Register the command and its recurrence on the command builder. The factory builds a fresh command for every pass:

```csharp
registry.AddCommands(commands => commands
    .RegisterFromAssembly(typeof(SendDueRemindersCommand).Assembly)
    .AddRecurring(
        () => new SendDueRemindersCommand { BatchSize = 50 },
        host =>
        {
            host.Interval = TimeSpan.FromMinutes(5);
            host.StartupDelay = TimeSpan.FromSeconds(30);
        }));
```

A command with a public parameterless constructor can use the shorter overload:

```csharp
commands.AddRecurring<ExpireStaleHoldsCommand>(host => host.Interval = TimeSpan.FromMinutes(1));
```

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| Register the command handler | Required | Every pass faults because no handler handles the command |
| Call `AddRecurring` or `AddRecurring<TCommand>` | Required | No loop runs for the command |
| Pass an identity factory for a tenant-required command | Required for that case | Composition fails naming the command and the registration |
| Register a lease store when `RequireLease` is true | Required for that case | Composition fails because no lease implementation is registered |

Each registration runs as its own background service through the host manifest, so it starts and stops with the host. Stagger `StartupDelay` across loops that share a database, so a host start does not send every recurring command at once. Timing values are validated when the module builds. A zero or negative interval or error backoff fails at boot rather than at the first pass.

## Identity and Root Mediation

The loop starts work outside any mediation, so a pass cannot inherit the identity of whoever triggered the host. Each pass runs as a root mediation inside `RootMediationScope`, with its own identity and cause, and never as a child of an ambient mediation. Without an identity factory, the pass resolves the identity from the registered `IExecutionIdentityProvider` or falls back to `ExecutionIdentity.Anonymous`. A registration for a command that declares a tenant requirement and supplies no identity factory fails composition instead of being denied on every pass:

```csharp
registry.AddCommands(commands => commands
    .RegisterFromAssembly(typeof(CloseStaleCartsCommand).Assembly)
    .AddRecurring(
        () => new CloseStaleCartsCommand("acme"),
        host => host.Interval = TimeSpan.FromMinutes(5),
        identity: command => ExecutionIdentity.ForTenant(command.TenantCode)));
```

The factory receives the command the pass built, so the identity can derive from per-pass values such as a tenant code carried on the command. Batch items share one identity in an atomic batch and carry their own identity per item otherwise. A tenant sweep always sends with the tenant identity, so it composes for a tenant-required command without an identity factory. Source reads for batches and sweeps run under `SourceIdentity`, which defaults to `ExecutionIdentity.System`, inside a root mediation scope.

## Options

| Option | Default | Behavior |
| --- | --- | --- |
| `Interval` | 1 minute | Wait between passes that report no more work |
| `StartupDelay` | `TimeSpan.Zero` | Delay after host start before the first pass |
| `ErrorBackoff` | 5 minutes | Wait after a pass throws, instead of `Interval` |
| `Schedule` | `null` | Align passes to schedule occurrences instead of `Interval` |
| `TenantSchedule` | `null` | Per-tenant occurrences on a sweep, instead of `Schedule` |
| `MissedOccurrencePolicy` | `Skip` | Skip missed occurrences, or fire one catch-up pass |
| `RequireLease` | `false` | Single-flight each pass through the named lease |
| `LeaseName` | Command type full name | Loops sharing a name single-flight against each other |
| `LeaseScope` | `Loop` | Lease covers the whole pass, one tenant, or one tenant occurrence |
| `SourceIdentity` | `ExecutionIdentity.System` | Identity batch and tenant source reads run under |

A pass that reports a full batch drains without idle waits. Return a result that implements `IRecurringWorkReport` and set `HasMoreWork` when the batch was full, and the next pass starts at once instead of waiting out the interval:

```csharp
public sealed record SendDueRemindersResult(int Sent, int BatchSize) : IRecurringWorkReport
{
    public bool HasMoreWork => Sent >= BatchSize;
}
```

Reporting is optional. A command with no result, or a result that does not implement the report, waits the full interval between sends. A pass that throws is logged and the loop continues after `ErrorBackoff`. An exception the concurrency predicate classifies as a lost race waits `Interval` instead, and no exception escapes the loop. Cancellation ends the loop at once, and the host shutdown token reaches the in-flight send.

## Send a Batch Each Pass

When each pass produces several commands, implement `IRecurringCommandBatchSource<TCommand>` for one command type and register the source with `AddRecurringBatch<TSource, TCommand>`. Each pass resolves the source from a fresh dispatch scope, builds the batch under the source identity inside a root mediation scope, and sends the items according to the batch isolation. The source can take scoped dependencies such as a database context.

```csharp
public interface IPendingReminderStore
{
    Task<IReadOnlyList<Guid>> ListDueShipmentIdsAsync(int batchSize, CancellationToken cancellationToken);
}

public sealed class DueReminderBatchSource : IRecurringCommandBatchSource<SendReminderCommand>
{
    private readonly IPendingReminderStore _store;

    public DueReminderBatchSource(IPendingReminderStore store) => _store = store;

    public async Task<RecurringCommandBatch<SendReminderCommand>> CreateBatchAsync(
        CancellationToken cancellationToken = default)
    {
        var due = await _store.ListDueShipmentIdsAsync(50, cancellationToken).ConfigureAwait(false);

        return RecurringCommandBatch<SendReminderCommand>.From(
            due.Select(static shipmentId => new SendReminderCommand(shipmentId)).ToList(),
            hasMoreWork: due.Count >= 50);
    }
}
```

```csharp
registry.AddCommands(commands => commands
    .RegisterFromAssembly(typeof(SendReminderCommand).Assembly)
    .AddRecurringBatch<DueReminderBatchSource, SendReminderCommand>(
        host => host.Interval = TimeSpan.FromMinutes(5)));
```

`RecurringBatchIsolation.Atomic` is the default. The items run one at a time in list order inside one dispatch scope with one unit-of-work commit, and the first denied, invalid, faulted, or cancelled command rolls the whole batch back. Every item of an atomic batch carries the same identity, or none. `RecurringBatchIsolation.PerItem` sends each item as its own mediation with its own identity, so one failing item is logged and counted and never stops the rest of the batch. Choose per-item isolation when items carry different tenant identities. Return `RecurringCommandBatch.Empty` when there is nothing to send. A command that needs the value another command produces does not belong in a batch, because items cannot see each other's results.

## Send One Command per Tenant

When each tenant needs its own pass of the same command, register a sweep with `AddRecurringForEachTenant<TCommand, TTenantSource>`. Each pass enumerates tenants through `IRecurringTenantSource`, builds one command per tenant, and sends it with `ExecutionIdentity.ForTenant(tenant)`. Failures stay isolated per tenant, so one tenant's refusal or fault never stops the rest of the sweep.

```csharp
public sealed record CloseStaleCartsCommand(string TenantCode) : ICommand;

registry.AddCommands(commands => commands
    .RegisterFromAssembly(typeof(CloseStaleCartsCommand).Assembly)
    .AddRecurringForEachTenant<CloseStaleCartsCommand, StoreTenantSource>(
        tenant => new CloseStaleCartsCommand(tenant),
        host => host.Interval = TimeSpan.FromMinutes(5)));
```

The tenant source is resolved from a fresh dispatch scope on every pass and can take scoped dependencies. Tenant identifiers are read before any command is sent. A sweep with no source registered fails composition.

## Align Passes to a Schedule

By default the loop waits `Interval` between passes. Set `Schedule` to align passes to wall-clock occurrences instead. The loop waits for the next occurrence before the first pass and between passes. A pass that reports more work still starts the next pass at once, and a pass that fails still waits `ErrorBackoff`. `StartupDelay` still applies after host start, before the loop aligns to its first occurrence.

The built-in schedules live on `RecurringSchedules`:

| Schedule | Behavior |
| --- | --- |
| `RecurringSchedules.Every(interval)` | Fires once per interval after the current time |
| `RecurringSchedules.DailyAt(time, zone)` | Fires once a day at a fixed local time, with `null` zone for UTC |
| `RecurringSchedules.WeeklyOn(day, time, zone)` | Fires once a week on a fixed weekday at a fixed local time |

```csharp
registry.AddCommands(commands => commands
    .RegisterFromAssembly(typeof(SendDueRemindersCommand).Assembly)
    .AddRecurring(
        () => new SendDueRemindersCommand { BatchSize = 50 },
        host => host.Schedule = RecurringSchedules.DailyAt(
            new TimeOnly(9, 0),
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"))));
```

A local time inside a daylight-saving gap resolves forward to the next valid instant. A local time inside a fall-back overlap resolves to the earlier occurrence. `Schedule` takes any `ISchedule` from `LiteBus.Runtime.Abstractions.Scheduling` with the single method `GetNextOccurrence`. Implementations must be thread-safe and free of side effects, because the loop calls them on every wait.

## Schedule with Cron Expressions

The opt-in package `LiteBus.Commands.Recurring.Schedules.Cron` builds schedules from cron expressions, parsed when the schedule is created. The shared form returns a schedule for one time zone, which a single-command or batch loop takes directly:

```csharp
registry.AddCommands(commands => commands
    .RegisterFromAssembly(typeof(SendDueRemindersCommand).Assembly)
    .AddRecurring(
        () => new SendDueRemindersCommand { BatchSize = 50 },
        host => host.Schedule = CronSchedules.FromExpression(
            "0 9 * * *",
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"))));
```

`CronExpressionFormat.Standard`, the default, reads five fields for minute, hour, day of month, month, and day of week. `CronExpressionFormat.IncludeSeconds` reads six fields with a leading second field. A blank expression fails with `ArgumentException`, an invalid expression fails with `FormatException`, and an undefined format fails with `ArgumentOutOfRangeException`, all when the schedule is created. A `null` zone reads times as UTC. An expression with no occurrence, such as February 30, returns no next occurrence and ends the loop.

A sweep whose tenants live in different time zones sets `TenantSchedule` instead of sharing one zone. The tenant form resolves one zone per tenant through `TenantZones.FromMetadata`, which reads the tenant record and its `TimeZoneId` on every wait:

```csharp
public static void ConfigureTenantSchedule(CommandModuleBuilder commands, ITenantMetadataProvider provider)
{
    commands
        .RegisterFromAssembly(typeof(CloseStaleCartsCommand).Assembly)
        .AddRecurringForEachTenant<CloseStaleCartsCommand, StoreTenantSource>(
            tenant => new CloseStaleCartsCommand(tenant),
            host => host.TenantSchedule = CronSchedules
                .FromExpression("0 0 * * *", TenantZones.FromMetadata(provider))
                .AsRecurringSchedule());
}
```

A tenant with no record, no zone, or an unknown zone reads local times as UTC. A sweep with `TenantSchedule` waits for the earliest occurrence across its tenants and each pass sends only for the tenants whose occurrence is due. Tenants with no due occurrence sit out the cycle. The `DailyAt` and `WeeklyOn` built-ins take the same per-tenant zone function. Single-command and batch loops ignore `TenantSchedule`.

## Catch Up a Missed Occurrence

A scheduled loop records each occurrence it runs and reads the last record to find occurrences that passed without running. `RecurringMissedOccurrencePolicy.Skip`, the default, waits for the next occurrence. `RecurringMissedOccurrencePolicy.FireOnce(window)` fires one catch-up pass when the most recent missed occurrence is inside its window. At most one catch-up pass runs per gap, for the most recent miss, and earlier misses stay skipped. Missed occurrences are logged with their count under either policy. A loop with no recorded history waits for the next occurrence after the current time and logs no miss. The window must be positive, because a zero or negative window fails composition.

```csharp
registry.AddCommands(commands => commands
    .RegisterFromAssembly(typeof(SendDueRemindersCommand).Assembly)
    .AddRecurring(
        () => new SendDueRemindersCommand { BatchSize = 50 },
        host =>
        {
            host.Schedule = RecurringSchedules.DailyAt(new TimeOnly(9, 0));
            host.MissedOccurrencePolicy = new RecurringMissedOccurrencePolicy.FireOnce(TimeSpan.FromMinutes(30));
        }));
```

The default occurrence store keeps occurrences in process memory, so a miss across a restart is best-effort until a durable store is registered. The lease packages below register durable occurrence stores behind the same port, so catch-up history survives restarts on PostgreSQL, SQLite, and Entity Framework Core.

## Run on Several Replicas

By default the loop runs on every host instance. A loop that must run on at most one instance at a time opts into single-flight with `RequireLease = true` and a registered lease store. Each pass first tries the named lease. A pass that cannot acquire it is skipped and the loop waits `Interval`. There is no standing leader, so the instance that runs varies from pass to pass. Loops sharing one explicit `LeaseName` single-flight against each other. A sweep divides single-flight with `LeaseScope`: `Loop` leases the whole pass, `Tenant` takes one lease per tenant around that tenant's send, and `TenantOccurrence` scopes the lease to one scheduled occurrence of one tenant. If a lease is lost mid-pass, the loop ends the busy period, releases the handle, and waits `ErrorBackoff` instead of sending further passes.

| Store | Register with | Package |
| --- | --- | --- |
| PostgreSQL | `UsePostgreSqlRecurringLease(...)` | `LiteBus.Commands.Recurring.Storage.PostgreSql` |
| Entity Framework Core | `UseEntityFrameworkCoreRecurringLease<TContext>()` | `LiteBus.Commands.Recurring.Storage.EntityFrameworkCore` |
| SQLite | `UseSqliteRecurringLease(...)` | `LiteBus.Commands.Recurring.Storage.Sqlite` |

```csharp
registry.AddCommands(commands => commands
    .RegisterFromAssembly(typeof(SendDueRemindersCommand).Assembly)
    .UsePostgreSqlRecurringLease(postgres =>
        postgres.UseConnectionString(configuration.GetConnectionString("OrdersDb")!))
    .AddRecurring(
        () => new SendDueRemindersCommand { BatchSize = 50 },
        host => host.RequireLease = true));
```

Each lease is one renewable row per name, renewed in the background while the pass runs and deleted on dispose by the holder that owns it. A holder whose process dies stops renewing, so its row becomes available to another replica once the lease duration lapses. The Entity Framework Core module maps its tables through `AddLiteBusRecurringModel` in `OnModelCreating`, and the application owns those tables through migrations. Stores that need no extra connection between statements work behind transaction-mode pooling.

No lease package is needed when the pass only writes a durable message. A pass that enqueues one outbox event, or accepts one idempotent inbox command, can run on every replica, because the outbox and inbox processors already lease and fence per message. Prefer that shape when the work already flows through the inbox or the outbox, and reserve `RequireLease` for loops whose pass does its work inline. Make the handler safe for concurrent execution in every other case, for example by claiming due rows with the database arbitrating between replicas.

## Combine Recurring Commands with Projections

A recurring command can feed a projection through the events its handler publishes, and both registrations sit beside the other axes. The compiled sample below registers a cron-scheduled recurring command and a projection in one composition:

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Policies/OrderPolicyAndDurableSnippets.cs#projection-and-recurring -->
```csharp
public sealed record OrderListReadModel(Guid OrderId, string Carrier, string TrackingNumber);

public sealed class OrderShipmentProjection : IProjection<OrderListReadModel, Guid, OrderShipped>
{
    public IReadOnlyList<ProjectionWrite<OrderListReadModel, Guid>> Project(OrderShipped @event) =>
    [
        new ProjectionWrite<OrderListReadModel, Guid>.Upsert(
            @event.OrderId,
            new OrderListReadModel(@event.OrderId, @event.Carrier, @event.TrackingNumber))
    ];
}

public sealed record SweepExpiredOrderHolds : ICommand;

public static class RecurringAndProjectionRegistration
{
    public static void Configure(ILiteBusBuilder liteBus)
    {
        liteBus.AddCommands(commands =>
        {
            commands.RegisterFromAssembly(typeof(SweepExpiredOrderHolds).Assembly);
            commands.AddRecurring(
                static () => new SweepExpiredOrderHolds(),
                host => host.Schedule = CronSchedules.FromExpression("*/5 * * * *", TimeZoneInfo.Utc));
        });

        liteBus.AddProjections(projections =>
        {
            projections.RegisterFromAssembly(typeof(OrderShipmentProjection).Assembly);
        });
    }
}
```

## Next

- [Projections](projections.md) for the read-model side of the sample above and the storage choices behind it.
- [Commands](../mediation/commands.md) for the mediation pipeline each pass runs through.
- [Transactional Outbox](../durable-messaging/outbox.md) for the durable-write pattern that needs no lease package.
