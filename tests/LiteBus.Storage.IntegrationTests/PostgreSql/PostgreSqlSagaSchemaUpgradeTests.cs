using LiteBus.Messaging.Abstractions;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Storage.PostgreSql;
using LiteBus.Storage.PostgreSql;
using LiteBus.Testing;
using Npgsql;

namespace LiteBus.Storage.IntegrationTests.PostgreSql;

/// <summary>
///     Verifies automatic PostgreSQL saga schema upgrades from version 1 to version 2.
/// </summary>
public sealed class PostgreSqlSagaSchemaUpgradeTests : IClassFixture<PostgreSqlFixture>
{
    /// <summary>
    ///     The shared PostgreSQL fixture that owns the test database.
    /// </summary>
    private readonly PostgreSqlFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PostgreSqlSagaSchemaUpgradeTests" /> class.
    /// </summary>
    /// <param name="fixture">The shared PostgreSQL fixture.</param>
    public PostgreSqlSagaSchemaUpgradeTests(PostgreSqlFixture fixture)
    {
        _fixture = fixture;
        Skip.IfNot(_fixture.IsAvailable, PostgreSqlFixture.DockerRequiredMessage);
    }

    /// <summary>
    ///     Verifies startup upgrades a shipped version 1 table to version 2 without losing rows.
    /// </summary>
    [SkippableFact]
    public async Task EnsureAsync_WhenVersion1TableExists_ShouldUpgradeToVersion2AndPreserveRows()
    {
        var options = CreateSagaStoreOptions();
        var correlation = new SagaCorrelation
        {
            CorrelationId = "order-upgrade",
            SagaDefinitionId = "orders"
        };

        await CreateVersion1TableAsync(_fixture.DataSource, options).ConfigureAwait(false);
        await InsertVersion1RowAsync(_fixture.DataSource, options, "order-upgrade", "orders", isCompleted: false).ConfigureAwait(false);
        await InsertVersion1RowAsync(_fixture.DataSource, options, "order-upgrade-completed", "orders", isCompleted: true).ConfigureAwait(false);

        await PostgreSqlSagaSchema.EnsureAsync(_fixture.DataSource, options).ConfigureAwait(false);
        await PostgreSqlSagaSchema.ValidateAsync(_fixture.DataSource, options).ConfigureAwait(false);

        var store = CreateStore(options);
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

    /// <summary>
    ///     Verifies a fresh database is created directly at version 2.
    /// </summary>
    [SkippableFact]
    public async Task EnsureAsync_WhenDatabaseIsFresh_ShouldCreateVersion2Directly()
    {
        var options = CreateSagaStoreOptions();

        await PostgreSqlSagaSchema.EnsureAsync(_fixture.DataSource, options).ConfigureAwait(false);
        await PostgreSqlSagaSchema.ValidateAsync(_fixture.DataSource, options).ConfigureAwait(false);

        var store = CreateStore(options);
        var correlation = new SagaCorrelation
        {
            CorrelationId = "order-fresh",
            SagaDefinitionId = "orders"
        };

        await store.SaveAndCompleteAsync(
            SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 1 }, 0),
            CancellationToken.None).ConfigureAwait(false);

        var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);
        loaded.Should().NotBeNull();
        loaded!.Status.Should().Be(SagaStatus.Completed);
    }

    private PostgreSqlSagaStore CreateStore(PostgreSqlSagaStoreOptions options)
    {
        return new PostgreSqlSagaStore(
            _fixture.DataSource,
            new SystemTextJsonMessageSerializer(),
            options);
    }

    private static PostgreSqlSagaStoreOptions CreateSagaStoreOptions()
    {
        return new PostgreSqlSagaStoreOptions
        {
            SchemaName = PostgreSqlTestInfrastructure.TestSchemaName,
            TableName = $"saga_{Guid.NewGuid():N}"
        };
    }

    private static async Task CreateVersion1TableAsync(NpgsqlDataSource dataSource, PostgreSqlSagaStoreOptions options)
    {
        var tableName = PostgreSqlIdentifier.Qualify(options.SchemaName, options.TableName);
        var connection = await dataSource.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var command = connection.CreateCommand();
            await using (command.ConfigureAwait(false))
            {
                command.CommandText = $"""
                    CREATE TABLE {tableName}
                    (
                        correlation_id          text        NOT NULL,
                        saga_type               text        NOT NULL,
                        tenant_id               text        NOT NULL DEFAULT '',
                        state_json              jsonb       NOT NULL,
                        optimistic_lock_version integer     NOT NULL,
                        is_completed            boolean     NOT NULL,
                        last_applied_message_id uuid        NULL,
                        created_at              timestamptz NOT NULL,
                        updated_at              timestamptz NOT NULL,
                        PRIMARY KEY (correlation_id, saga_type, tenant_id)
                    );
                    """;
                await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
        }
    }

    private static async Task InsertVersion1RowAsync(
        NpgsqlDataSource dataSource,
        PostgreSqlSagaStoreOptions options,
        string correlationId,
        string sagaDefinitionId,
        bool isCompleted)
    {
        var tableName = PostgreSqlIdentifier.Qualify(options.SchemaName, options.TableName);
        var now = DateTimeOffset.UtcNow;
        var connection = await dataSource.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var command = connection.CreateCommand();
            await using (command.ConfigureAwait(false))
            {
                command.CommandText = $"""
                    INSERT INTO {tableName}
                        (correlation_id, saga_type, tenant_id, state_json, optimistic_lock_version, is_completed, created_at, updated_at)
                    VALUES (@correlationId, @sagaType, @tenantId, @stateJson, 1, @isCompleted, @createdAt, @updatedAt);
                    """;
                command.Parameters.AddWithValue("correlationId", correlationId);
                command.Parameters.AddWithValue("sagaType", sagaDefinitionId);
                command.Parameters.AddWithValue("tenantId", string.Empty);
                command.Parameters.AddWithValue("stateJson", NpgsqlTypes.NpgsqlDbType.Jsonb, """{"Step":1}""");
                command.Parameters.AddWithValue("isCompleted", isCompleted);
                command.Parameters.AddWithValue("createdAt", now);
                command.Parameters.AddWithValue("updatedAt", now);
                await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
        }
    }

    private sealed class TestSagaState
    {
        public int Step { get; set; }
    }
}
