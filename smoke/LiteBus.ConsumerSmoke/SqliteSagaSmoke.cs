using LiteBus.Messaging;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Storage.Sqlite;

namespace LiteBus.ConsumerSmoke;

/// <summary>
///     Drives the native SQLite saga store through save, load, checkpoint update, and completion on a temporary
///     database file, with no database server.
/// </summary>
internal static class SqliteSagaSmoke
{
    /// <summary>
    ///     Runs the SQLite saga scenario.
    /// </summary>
    /// <returns>A task that completes when the scenario has passed.</returns>
    internal static async Task RunAsync()
    {
        await using var database = new TempSqliteDatabase();
        await SqliteSagaSchema.EnsureAsync(database.Factory).ConfigureAwait(false);

        var store = new SqliteSagaStore(database.Factory, new SystemTextJsonMessageSerializer());
        var correlation = new SagaCorrelation
        {
            CorrelationId = $"smoke-sqlite-saga-{Guid.NewGuid():N}",
            SagaDefinitionId = "smoke-saga"
        };

        await store.SaveAsync(new SagaSaveItem<SmokeSagaState>(
            correlation,
            new SmokeSagaState { Step = 1, Note = "created" },
            0)).ConfigureAwait(false);

        var loaded = await store.LoadAsync<SmokeSagaState>(correlation).ConfigureAwait(false);
        Smoke.Expect(loaded is not null && loaded.State.Step == 1 && loaded.State.Note == "created", "the saved SQLite saga state loads");

        loaded!.State.Step = 2;
        await store.SaveAsync(new SagaSaveItem<SmokeSagaState>(correlation, loaded.State, loaded.Version)).ConfigureAwait(false);

        var checkpoint = await store.LoadAsync<SmokeSagaState>(correlation).ConfigureAwait(false);
        Smoke.Expect(checkpoint is not null && checkpoint.State.Step == 2, "the SQLite saga checkpoint update persists");

        await store.CompleteAsync(new SagaCompleteItem(correlation, checkpoint!.Version)).ConfigureAwait(false);

        var completed = await store.LoadAsync<SmokeSagaState>(correlation).ConfigureAwait(false);
        Smoke.Expect(completed is not null && completed.IsCompleted, "the SQLite saga ends completed");
    }
}

/// <summary>
///     The saga state the SQLite and PostgreSQL saga scenarios persist.
/// </summary>
internal sealed class SmokeSagaState
{
    /// <summary>
    ///     Gets or sets the workflow step the state has reached.
    /// </summary>
    public int Step { get; set; }

    /// <summary>
    ///     Gets or sets a free-form note carried with the state.
    /// </summary>
    public string Note { get; set; } = string.Empty;
}
