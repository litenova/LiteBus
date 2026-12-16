using AwesomeAssertions;
using LiteBus.Commands.Recurring.Storage.PostgreSql;
using LiteBus.Commands.Recurring.Storage.Sqlite;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Enterprise.UnitTests.Recurring;

/// <summary>
///     Verifies that recurring lease options reject blank schema and table names at validation time.
/// </summary>
public sealed class RecurringLeaseOptionsValidationTests
{
    /// <summary>
    ///     Verifies that SQLite options reject a blank leases table name.
    /// </summary>
    [Fact]
    public void SqliteOptions_RejectBlankTableName()
    {
        var options = new SqliteRecurringLeaseOptions { TableName = " " };

        var act = () => options.Validate();

        act.Should().Throw<ArgumentException>();
    }

    /// <summary>
    ///     Verifies that SQLite options reject a blank occurrences table name.
    /// </summary>
    [Fact]
    public void SqliteOptions_RejectBlankOccurrenceTableName()
    {
        var options = new SqliteRecurringLeaseOptions { OccurrenceTableName = " " };

        var act = () => options.Validate();

        act.Should().Throw<ArgumentException>();
    }

    /// <summary>
    ///     Verifies that PostgreSQL options reject a blank schema name.
    /// </summary>
    [Fact]
    public void PostgreSqlOptions_RejectBlankSchemaName()
    {
        var options = new PostgreSqlRecurringLeaseOptions { SchemaName = " " };

        var act = () => options.Validate();

        act.Should().Throw<ArgumentException>();
    }

    /// <summary>
    ///     Verifies that PostgreSQL options reject a blank leases table name.
    /// </summary>
    [Fact]
    public void PostgreSqlOptions_RejectBlankTableName()
    {
        var options = new PostgreSqlRecurringLeaseOptions { TableName = " " };

        var act = () => options.Validate();

        act.Should().Throw<ArgumentException>();
    }

    /// <summary>
    ///     Verifies that PostgreSQL options reject a blank occurrences table name.
    /// </summary>
    [Fact]
    public void PostgreSqlOptions_RejectBlankOccurrenceTableName()
    {
        var options = new PostgreSqlRecurringLeaseOptions { OccurrenceTableName = " " };

        var act = () => options.Validate();

        act.Should().Throw<ArgumentException>();
    }

    /// <summary>
    ///     Verifies that the SQLite occurrence store rejects blank table names at construction.
    /// </summary>
    [Fact]
    public void SqliteOccurrenceStore_RejectsBlankOccurrenceTableNameAtConstruction()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"litebus-recurring-options-{Guid.NewGuid():N}.db");
        using var factory = new SqliteConnectionFactory($"Data Source={dbPath}");

        var act = () => new SqliteRecurringOccurrenceStore(
            factory,
            new SqliteRecurringLeaseOptions { OccurrenceTableName = " " });

        act.Should().Throw<ArgumentException>();
    }

    /// <summary>
    ///     Verifies that SQLite schema validation rejects blank table names before touching the database.
    /// </summary>
    [Fact]
    public async Task SqliteLeaseSchemaValidate_RejectsBlankTableName()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"litebus-recurring-options-{Guid.NewGuid():N}.db");
        using var factory = new SqliteConnectionFactory($"Data Source={dbPath}");

        var act = async () => await SqliteRecurringLeaseSchema.ValidateAsync(
                factory,
                new SqliteRecurringLeaseOptions { TableName = " " },
                CancellationToken.None)
            .ConfigureAwait(false);

        await act.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
    }
}
