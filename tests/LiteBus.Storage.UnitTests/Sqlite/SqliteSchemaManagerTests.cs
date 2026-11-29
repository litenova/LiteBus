using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.UnitTests.Sqlite;

/// <summary>
///     Verifies schema creation, idempotent re-runs, validation, and drift detection.
/// </summary>
public sealed class SqliteSchemaManagerTests
{
    /// <summary>
    ///     Verifies that ensure creates the store table, its index, and the recorded schema version.
    /// </summary>
    /// <returns>A task that completes when the created schema has been inspected.</returns>
    [Fact]
    public async Task EnsureAsync_creates_table_index_and_records_version()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");

        await using (factory.ConfigureAwait(false))
        {
            var options = new SchemaTestOptions();

            await SqliteSchemaManager.EnsureAsync(factory, options, Definition(), CancellationToken.None)
                .ConfigureAwait(false);

            using var lease = await factory.OpenConnectionAsync().ConfigureAwait(false);

            (await TableCountAsync(lease.Connection, options.TableName).ConfigureAwait(false)).Should().Be(1);
            (await IndexCountAsync(lease.Connection, UnquotedIndexName(options.TableName)).ConfigureAwait(false)).Should().Be(1);
            (await RecordedVersionAsync(lease.Connection, options).ConfigureAwait(false)).Should().Be(1);
        }
    }

    /// <summary>
    ///     Verifies that running ensure twice is idempotent.
    /// </summary>
    /// <returns>A task that completes when the second run has been inspected.</returns>
    [Fact]
    public async Task EnsureAsync_is_idempotent_on_a_second_run()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");

        await using (factory.ConfigureAwait(false))
        {
            var options = new SchemaTestOptions();

            await SqliteSchemaManager.EnsureAsync(factory, options, Definition(), CancellationToken.None)
                .ConfigureAwait(false);
            await SqliteSchemaManager.EnsureAsync(factory, options, Definition(), CancellationToken.None)
                .ConfigureAwait(false);

            using var lease = await factory.OpenConnectionAsync().ConfigureAwait(false);

            (await TableCountAsync(lease.Connection, options.TableName).ConfigureAwait(false)).Should().Be(1);
            (await IndexCountAsync(lease.Connection, UnquotedIndexName(options.TableName)).ConfigureAwait(false)).Should().Be(1);
            (await RecordedVersionAsync(lease.Connection, options).ConfigureAwait(false)).Should().Be(1);
        }
    }

    /// <summary>
    ///     Verifies that validation succeeds for a schema produced by ensure.
    /// </summary>
    /// <returns>A task that completes when validation succeeds.</returns>
    [Fact]
    public async Task ValidateAsync_succeeds_for_a_matching_schema()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");

        await using (factory.ConfigureAwait(false))
        {
            var options = new SchemaTestOptions();

            await SqliteSchemaManager.EnsureAsync(factory, options, Definition(), CancellationToken.None)
                .ConfigureAwait(false);

            var act = async () => await SqliteSchemaManager
                .ValidateAsync(factory, options, Definition(), CancellationToken.None)
                .ConfigureAwait(false);

            await act.Should().NotThrowAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that validation reports a missing store table as schema drift.
    /// </summary>
    /// <returns>A task that completes when the drift exception has been asserted.</returns>
    [Fact]
    public async Task ValidateAsync_throws_when_the_table_is_missing()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");

        await using (factory.ConfigureAwait(false))
        {
            var options = new SchemaTestOptions();

            var act = async () => await SqliteSchemaManager
                .ValidateAsync(factory, options, Definition(), CancellationToken.None)
                .ConfigureAwait(false);

            var failure = await act.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);

            failure.Which.Component.Should().Be("test_widgets");
            failure.Which.TableName.Should().Be(options.TableName);
            failure.Which.ExpectedVersion.Should().Be(1);
            failure.Which.ActualVersion.Should().BeNull();
            failure.Which.Details.Should().Contain("does not exist");
        }
    }

    /// <summary>
    ///     Verifies that validation reports a missing required column.
    /// </summary>
    /// <returns>A task that completes when the drift exception has been asserted.</returns>
    [Fact]
    public async Task ValidateAsync_throws_when_a_required_column_is_missing()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");

        await using (factory.ConfigureAwait(false))
        {
            var options = new SchemaTestOptions();
            using (var lease = await factory.OpenConnectionAsync().ConfigureAwait(false))
            {
                await ExecuteAsync(
                        lease.Connection,
                        $"CREATE TABLE {SqliteIdentifier.Quote(options.TableName)} (id INTEGER PRIMARY KEY, name TEXT NOT NULL);",
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }

            var act = async () => await SqliteSchemaManager
                .ValidateAsync(factory, options, Definition(), CancellationToken.None)
                .ConfigureAwait(false);

            var failure = await act.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);

            failure.Which.Details.Should().Contain("Missing columns");
            failure.Which.Details.Should().Contain("created_at");
        }
    }

    /// <summary>
    ///     Verifies that validation reports a column declared with the wrong SQLite type.
    /// </summary>
    /// <returns>A task that completes when the drift exception has been asserted.</returns>
    [Fact]
    public async Task ValidateAsync_throws_when_a_column_type_is_altered()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");

        await using (factory.ConfigureAwait(false))
        {
            var options = new SchemaTestOptions();
            using (var lease = await factory.OpenConnectionAsync().ConfigureAwait(false))
            {
                await ExecuteAsync(
                        lease.Connection,
                        $"CREATE TABLE {SqliteIdentifier.Quote(options.TableName)} (id INTEGER PRIMARY KEY, name TEXT NOT NULL, created_at TEXT NOT NULL);",
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }

            var act = async () => await SqliteSchemaManager
                .ValidateAsync(factory, options, Definition(), CancellationToken.None)
                .ConfigureAwait(false);

            var failure = await act.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);

            failure.Which.Details.Should().Contain("Column type mismatches");
            failure.Which.Details.Should().Contain("created_at");
        }
    }

    /// <summary>
    ///     Verifies that validation reports a dropped required index.
    /// </summary>
    /// <returns>A task that completes when the drift exception has been asserted.</returns>
    [Fact]
    public async Task ValidateAsync_throws_when_a_required_index_is_missing()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");

        await using (factory.ConfigureAwait(false))
        {
            var options = new SchemaTestOptions();

            await SqliteSchemaManager.EnsureAsync(factory, options, Definition(), CancellationToken.None)
                .ConfigureAwait(false);

            using (var lease = await factory.OpenConnectionAsync().ConfigureAwait(false))
            {
                await ExecuteAsync(
                        lease.Connection,
                        $"DROP INDEX {UnquotedIndexName(options.TableName)};",
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }

            var act = async () => await SqliteSchemaManager
                .ValidateAsync(factory, options, Definition(), CancellationToken.None)
                .ConfigureAwait(false);

            var failure = await act.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);

            failure.Which.Details.Should().Contain("Missing indexes");
        }
    }

    /// <summary>
    ///     Verifies that validation reports a recorded version that no longer matches the contract.
    /// </summary>
    /// <returns>A task that completes when the drift exception has been asserted.</returns>
    [Fact]
    public async Task ValidateAsync_throws_when_the_recorded_version_is_stale()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");

        await using (factory.ConfigureAwait(false))
        {
            var options = new SchemaTestOptions();

            await SqliteSchemaManager.EnsureAsync(factory, options, Definition(), CancellationToken.None)
                .ConfigureAwait(false);

            using (var lease = await factory.OpenConnectionAsync().ConfigureAwait(false))
            {
                await ExecuteAsync(
                        lease.Connection,
                        $"UPDATE {SqliteIdentifier.Quote(options.MetadataTableName)} SET version = 2;",
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }

            var act = async () => await SqliteSchemaManager
                .ValidateAsync(factory, options, Definition(), CancellationToken.None)
                .ConfigureAwait(false);

            var failure = await act.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);

            failure.Which.ActualVersion.Should().Be(2);
            failure.Which.Details.Should().Contain("recorded schema version does not match");
        }
    }

    /// <summary>
    ///     Builds a minimal version-1 component definition for a test widget table.
    /// </summary>
    /// <returns>The schema definition.</returns>
    private static SqliteComponentSchemaDefinition Definition()
    {
        return new SqliteComponentSchemaDefinition
        {
            Component = "test_widgets",
            CurrentSchemaVersion = 1,
            VersionColumnSets = [["id", "name", "created_at"]],
            RequiredColumnDataTypes = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["id"] = "INTEGER",
                ["name"] = "TEXT",
                ["created_at"] = "BIGINT"
            },
            SqlFiles = [],
            BuildBaselineCreateScript = options =>
                $"CREATE TABLE IF NOT EXISTS {SqliteIdentifier.Quote(options.TableName)} (id INTEGER PRIMARY KEY, name TEXT NOT NULL, created_at BIGINT NOT NULL);",
            BuildEnsureIndexesScript = options =>
                $"CREATE INDEX IF NOT EXISTS {UnquotedIndexName(options.TableName)} ON {SqliteIdentifier.Quote(options.TableName)} (name);",
            BuildCreateScript = options =>
                $"CREATE TABLE IF NOT EXISTS {SqliteIdentifier.Quote(options.TableName)} (id INTEGER PRIMARY KEY, name TEXT NOT NULL, created_at BIGINT NOT NULL);",
            GetRequiredIndexNames = options => [SqliteIdentifier.UnquotedIndexName(options.TableName, "name_idx")]
        };
    }

    /// <summary>
    ///     Builds the unquoted name of the index required by the test definition.
    /// </summary>
    /// <param name="table">The unquoted store table name.</param>
    /// <returns>The unquoted index name as stored in <c>sqlite_master</c>.</returns>
    private static string UnquotedIndexName(string table)
    {
        return SqliteIdentifier.UnquotedIndexName(table, "name_idx");
    }

    /// <summary>
    ///     Executes a non-query statement against an open connection.
    /// </summary>
    /// <param name="connection">The open connection.</param>
    /// <param name="sql">The statement to execute.</param>
    /// <param name="cancellationToken">A token used to cancel execution.</param>
    /// <returns>A task that completes when the statement has executed.</returns>
    private static async Task ExecuteAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Counts tables with the supplied name in <c>sqlite_master</c>.
    /// </summary>
    /// <param name="connection">The open connection.</param>
    /// <param name="tableName">The unquoted table name.</param>
    /// <returns>The number of matching tables.</returns>
    private static async Task<long> TableCountAsync(SqliteConnection connection, string tableName)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = @name;";
        command.Parameters.AddWithValue("@name", tableName);
        var result = await command.ExecuteScalarAsync(CancellationToken.None).ConfigureAwait(false);
        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Counts indexes with the supplied name in <c>sqlite_master</c>.
    /// </summary>
    /// <param name="connection">The open connection.</param>
    /// <param name="indexName">The unquoted index name.</param>
    /// <returns>The number of matching indexes.</returns>
    private static async Task<long> IndexCountAsync(SqliteConnection connection, string indexName)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = @name;";
        command.Parameters.AddWithValue("@name", indexName);
        var result = await command.ExecuteScalarAsync(CancellationToken.None).ConfigureAwait(false);
        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Reads the schema version recorded for the test component.
    /// </summary>
    /// <param name="connection">The open connection.</param>
    /// <param name="options">The store table options.</param>
    /// <returns>The recorded schema version.</returns>
    private static async Task<long> RecordedVersionAsync(SqliteConnection connection, ISqliteStoreTableOptions options)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            $"SELECT version FROM {SqliteIdentifier.Quote(options.MetadataTableName)} WHERE component = @component;";
        command.Parameters.AddWithValue("@component", "test_widgets");
        var result = await command.ExecuteScalarAsync(CancellationToken.None).ConfigureAwait(false);
        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }
}

/// <summary>
///     Supplies store table names for schema manager tests.
/// </summary>
internal sealed class SchemaTestOptions : ISqliteStoreTableOptions
{
    /// <inheritdoc />
    public string TableName { get; init; } = "widgets";

    /// <inheritdoc />
    public string MetadataTableName { get; init; } = "litebus_schema_versions";

    /// <inheritdoc />
    public ISqliteSchemaLogger? Logger => null;
}
