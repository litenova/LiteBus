using LiteBus.Commands.Abstractions;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Outbox.Abstractions;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.OutboxIntegration;
using LiteBus.Saga.Storage.PostgreSql;
using Npgsql;

namespace LiteBus.ConsumerSmoke;

/// <summary>
///     Drives the PostgreSQL saga store from an orchestrator trigger through a step checkpoint and completion, and
///     schedules and cancels one saga wakeup through the outbox integration scheduler.
/// </summary>
internal static class SagaPostgreSqlSmoke
{
    /// <summary>
    ///     Runs the PostgreSQL saga scenario.
    /// </summary>
    /// <param name="connectionString">The PostgreSQL connection string.</param>
    /// <returns>A task that completes when the scenario has passed.</returns>
    internal static async Task RunAsync(string connectionString)
    {
        await using var dataSource = new NpgsqlDataSourceBuilder(connectionString).Build();
        var options = new PostgreSqlSagaStoreOptions { SchemaName = "litebus_smoke_saga_pg" };
        await PostgreSqlSagaSchema.EnsureAsync(dataSource, options).ConfigureAwait(false);

        var store = new PostgreSqlSagaStore(dataSource, new SystemTextJsonMessageSerializer(), options);
        var orchestrator = new SmokeSagaOrchestrator();
        var trigger = new SmokeSagaTrigger($"order-{Guid.NewGuid():N}");
        var correlation = new SagaCorrelation
        {
            CorrelationId = orchestrator.CorrelationKey(trigger),
            SagaDefinitionId = orchestrator.SagaDefinitionId
        };

        await store.SaveAsync(new SagaSaveItem<SmokeSagaState>(
            correlation,
            orchestrator.CreateInitialState(trigger),
            0)).ConfigureAwait(false);

        var loaded = await store.LoadAsync<SmokeSagaState>(correlation).ConfigureAwait(false);
        Smoke.Expect(loaded is not null && loaded.State.Step == 1, "the orchestrator trigger state persists in PostgreSQL");

        loaded!.State.Step = 2;
        await store.SaveAsync(new SagaSaveItem<SmokeSagaState>(correlation, loaded.State, loaded.Version)).ConfigureAwait(false);

        var checkpoint = await store.LoadAsync<SmokeSagaState>(correlation).ConfigureAwait(false);
        Smoke.Expect(checkpoint is not null && checkpoint.State.Step == 2, "the PostgreSQL saga step checkpoint persists");

        await store.CompleteAsync(new SagaCompleteItem(correlation, checkpoint!.Version)).ConfigureAwait(false);

        var completed = await store.LoadAsync<SmokeSagaState>(correlation).ConfigureAwait(false);
        Smoke.Expect(completed is not null && completed.IsCompleted, "the PostgreSQL saga ends completed");

        var outbox = new RecordingOutbox();
        var purgeStore = new CountingPurgeStore();
        ISagaScheduler scheduler = new SagaScheduler(outbox, new EmptyOutboxMessageQuery(), purgeStore);
        var scheduleKey = $"smoke-wakeup-{Guid.NewGuid():N}";

        await scheduler.ScheduleAfterAsync(
            new SmokeSagaWakeup(trigger.OrderId),
            TimeSpan.FromMinutes(1),
            scheduleKey).ConfigureAwait(false);
        Smoke.Expect(outbox.EnqueuedCount == 1, "the saga wakeup is enqueued through the outbox writer");

        await scheduler.CancelScheduledAsync(scheduleKey).ConfigureAwait(false);
        Smoke.Expect(purgeStore.PurgeCount >= 1, "cancelling the saga wakeup purges its pending row");
    }
}

/// <summary>
///     A trigger message that starts the smoke saga.
/// </summary>
internal sealed record SmokeSagaTrigger(string OrderId);

/// <summary>
///     A wakeup message the saga scheduler enqueues into the outbox.
/// </summary>
internal sealed record SmokeSagaWakeup(string OrderId);

/// <summary>
///     The one-step orchestrator the PostgreSQL saga scenario drives.
/// </summary>
internal sealed class SmokeSagaOrchestrator : ISagaOrchestrator<SmokeSagaState, SmokeSagaTrigger>
{
    /// <inheritdoc />
    public string SagaDefinitionId => "smoke-saga";

    /// <inheritdoc />
    public IReadOnlyList<SagaStep<SmokeSagaState>> Steps =>
    [
        new SagaStep<SmokeSagaState>(
            "smoke-step",
            static (_, _, _) => Task.FromResult<StepOutcome>(new StepOutcome.Completed()),
            [])
    ];

    /// <inheritdoc />
    public string CorrelationKey(SmokeSagaTrigger trigger)
    {
        return trigger.OrderId;
    }

    /// <inheritdoc />
    public SmokeSagaState CreateInitialState(SmokeSagaTrigger trigger)
    {
        return new SmokeSagaState { Step = 1, Note = trigger.OrderId };
    }

    /// <inheritdoc />
    public Task CompleteAsync(SmokeSagaState state, ICommandMediator commands, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}

/// <summary>
///     An outbox writer test double that records enqueues and returns receipts without a store.
/// </summary>
internal sealed class RecordingOutbox : IOutbox
{
    /// <summary>
    ///     Gets the number of enqueues recorded.
    /// </summary>
    internal int EnqueuedCount { get; private set; }

    /// <inheritdoc />
    public Task<OutboxReceipt<TEvent>> EnqueueAsync<TEvent>(
        OutboxEnqueueItem<TEvent> item,
        CancellationToken cancellationToken = default)
        where TEvent : notnull
    {
        EnqueuedCount++;
        return Task.FromResult(new OutboxReceipt<TEvent>
        {
            Id = Guid.NewGuid(),
            MessageType = typeof(TEvent),
            Contract = new MessageContractReference { Name = "smoke.saga.wakeup", Version = 1 },
            StoredAt = DateTimeOffset.UtcNow
        });
    }

    /// <inheritdoc />
    public Task<OutboxReceipt> EnqueueAsync(OutboxEnqueueItem item, CancellationToken cancellationToken = default)
    {
        EnqueuedCount++;
        return Task.FromResult(new OutboxReceipt
        {
            Id = Guid.NewGuid(),
            MessageType = item.MessageType,
            Contract = new MessageContractReference { Name = "smoke.saga.wakeup", Version = 1 },
            StoredAt = DateTimeOffset.UtcNow
        });
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<OutboxReceipt>> EnqueueBatchAsync(
        IReadOnlyList<OutboxEnqueueItem> items,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<OutboxReceipt>>([]);
    }
}

/// <summary>
///     An outbox message query that returns no rows.
/// </summary>
internal sealed class EmptyOutboxMessageQuery : IOutboxMessageQuery
{
    /// <inheritdoc />
    public Task<OutboxMessagePage> QueryAsync(
        OutboxMessageFilter filter,
        OutboxMessagePageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(new OutboxMessagePage([], false, null));
    }
}

/// <summary>
///     An outbox purge store that counts purges and deletes nothing.
/// </summary>
internal sealed class CountingPurgeStore : IOutboxPurgeStore
{
    /// <summary>
    ///     Gets the number of purges recorded.
    /// </summary>
    internal int PurgeCount { get; private set; }

    /// <inheritdoc />
    public Task<int> PurgeAsync(OutboxMessageFilter filter, CancellationToken cancellationToken = default)
    {
        PurgeCount++;
        return Task.FromResult(0);
    }
}
