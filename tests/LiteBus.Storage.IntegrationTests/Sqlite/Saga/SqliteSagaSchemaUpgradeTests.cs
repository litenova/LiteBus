using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Storage.Sqlite;
using LiteBus.Storage.IntegrationTests.Sqlite.Commands;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Saga;

/// <summary>
///     Verifies automatic SQLite saga schema upgrades from version 1 to version 2.
/// </summary>
public sealed class SqliteSagaSchemaUpgradeTests : IAsyncLifetime, IDisposable
{
    /// <summary>
    ///     The temporary database disposed after the test class instance finishes.
    /// </summary>
    private SqliteTestDatabase? _database;

    /// <inheritdoc />
    public Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        return Task.CompletedTask;
    }

    /// <summary>
    ///     Verifies startup upgrades a version 1 table to version 2 without losing rows.
    /// </summary>
    [SkippableFact]
    public async Task EnsureAsync_WhenVersion1TableExists_ShouldUpgradeToVersion2AndPreserveRows()
    {
        var database = _database!;
        var options = new SqliteSagaStoreOptions
        {
            TableName = $"saga_{Guid.NewGuid():N}"
        };
        var correlation = new SagaCorrelation
        {
            CorrelationId = "order-upgrade",
            SagaDefinitionId = "orders"
        };

        await CreateVersion1TableAsync(database, options.TableName).ConfigureAwait(false);
        await InsertVersion1RowAsync(database, options.TableName, "order-upgrade", "orders", isCompleted: false).ConfigureAwait(false);
        await InsertVersion1RowAsync(database, options.TableName, "order-upgrade-completed", "orders", isCompleted: true).ConfigureAwait(false);

        var factory = database.CreateFactory();
        await using (factory.ConfigureAwait(false))
        {
            await SqliteSagaSchema.EnsureAsync(factory, options).ConfigureAwait(false);
            await SqliteSagaSchema.ValidateAsync(factory, options).ConfigureAwait(false);

            var store = new SqliteSagaStore(factory, new SystemTextJsonMessageSerializer(), options);
            var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);

            loaded.Should().NotBeNull();
            loaded!.State.Step.Should().Be(1);
            loaded.Version.Should().Be(1);
            loaded.Status.Should().Be(SagaStatus.Running);
            loaded.StatusReason.Should().BeNull();
            loaded.IsCompleted.Should().BeFalse();

            await store.SaveAsync(
                SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 2 }, 1),
                CancellationToken.None).ConfigureAwait(false);

            var saved = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);
            saved!.State.Step.Should().Be(2);
            saved.Version.Should().Be(2);

            var completedCorrelation = new SagaCorrelation
            {
                CorrelationId = "order-upgrade-completed",
                SagaDefinitionId = "orders"
            };
            var completed = await store.LoadAsync<TestSagaState>(completedCorrelation, CancellationToken.None).ConfigureAwait(false);

            completed.Should().NotBeNull();
            completed!.Status.Should().Be(SagaStatus.Completed);
            completed.IsCompleted.Should().BeTrue();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _database?.Dispose();
        _database = null;
    }

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        if (_database is not null)
        {
            await _database.DisposeAsync().ConfigureAwait(false);
            _database = null;
        }
    }

    private static async Task CreateVersion1TableAsync(SqliteTestDatabase database, string tableName)
    {
        using var connection = await database.OpenConnectionAsync().ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            CREATE TABLE "{tableName}"
            (
                correlation_id          TEXT    NOT NULL,
                saga_type               TEXT    NOT NULL,
                tenant_id               TEXT    NOT NULL DEFAULT '',
                state_json              TEXT    NOT NULL,
                optimistic_lock_version INTEGER NOT NULL,
                is_completed            INTEGER NOT NULL,
                last_applied_message_id TEXT    NULL,
                created_at              INTEGER NOT NULL,
                updated_at              INTEGER NOT NULL,
                PRIMARY KEY (correlation_id, saga_type, tenant_id)
            );
            """;
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task InsertVersion1RowAsync(
        SqliteTestDatabase database,
        string tableName,
        string correlationId,
        string sagaDefinitionId,
        bool isCompleted)
    {
        var now = DateTimeOffset.UtcNow.UtcTicks;
        using var connection = await database.OpenConnectionAsync().ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            INSERT INTO "{tableName}"
                (correlation_id, saga_type, tenant_id, state_json, optimistic_lock_version, is_completed, created_at, updated_at)
            VALUES (@correlationId, @sagaType, @tenantId, @stateJson, 1, @isCompleted, @createdAt, @updatedAt);
            """;
        command.Parameters.Add("@correlationId", SqliteType.Text).Value = correlationId;
        command.Parameters.Add("@sagaType", SqliteType.Text).Value = sagaDefinitionId;
        command.Parameters.Add("@tenantId", SqliteType.Text).Value = string.Empty;
        command.Parameters.Add("@stateJson", SqliteType.Text).Value = """{"Step":1}""";
        command.Parameters.Add("@isCompleted", SqliteType.Integer).Value = isCompleted ? 1 : 0;
        command.Parameters.Add("@createdAt", SqliteType.Integer).Value = now;
        command.Parameters.Add("@updatedAt", SqliteType.Integer).Value = now;
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private sealed class TestSagaState
    {
        public int Step { get; set; }
    }
}
