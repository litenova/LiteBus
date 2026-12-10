using System;
using System.Globalization;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Storage.UnitTests.Sqlite;

/// <summary>
///     Verifies SQLite identifier quoting, deterministic index names, and table reference formatting.
/// </summary>
public sealed class SqliteIdentifierTests
{
    /// <summary>
    ///     Verifies that a simple identifier is wrapped in double quotes.
    /// </summary>
    [Fact]
    public void Quote_wraps_a_simple_identifier()
    {
        SqliteIdentifier.Quote("inbox_messages").Should().Be("\"inbox_messages\"");
    }

    /// <summary>
    ///     Verifies that embedded double quotes are escaped by doubling them.
    /// </summary>
    [Fact]
    public void Quote_escapes_embedded_double_quotes()
    {
        SqliteIdentifier.Quote("weird\"name").Should().Be("\"weird\"\"name\"");
    }

    /// <summary>
    ///     Verifies that blank identifiers and identifiers containing a null character are rejected.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bad\0name")]
    public void Quote_rejects_invalid_identifiers(string? identifier)
    {
        var action = () => SqliteIdentifier.Quote(identifier!);

        action.Should().Throw<ArgumentException>();
    }

    /// <summary>
    ///     Verifies that index names are derived from the table name and suffix in both quoted and unquoted forms.
    /// </summary>
    [Fact]
    public void IndexName_builds_a_deterministic_name_from_table_and_suffix()
    {
        var unquoted = SqliteIdentifier.UnquotedIndexName("orders", "unique_ref");

        unquoted.Should().Be("orders_unique_ref");
        SqliteIdentifier.IndexName("orders", "unique_ref").Should().Be("\"orders_unique_ref\"");
    }

    /// <summary>
    ///     Verifies that characters outside the SQLite-safe set become underscores.
    /// </summary>
    [Fact]
    public void UnquotedIndexName_replaces_non_identifier_characters()
    {
        SqliteIdentifier.UnquotedIndexName("a-b.c", "ix!").Should().Be("a_b_c_ix_");
    }

    /// <summary>
    ///     Verifies that long index names are bounded and remain stable across calls.
    /// </summary>
    [Fact]
    public void UnquotedIndexName_bounds_long_names_with_a_stable_hash()
    {
        var table = new string('t', 70);
        var fullName = $"{table}_idx";
        var expected = fullName[..48] + "_" + SqliteIdentifier.StableHash(fullName).ToString("x8", CultureInfo.InvariantCulture);

        var first = SqliteIdentifier.UnquotedIndexName(table, "idx");
        var second = SqliteIdentifier.UnquotedIndexName(table, "idx");

        first.Should().Be(expected);
        first.Should().HaveLength(57);
        second.Should().Be(first);
    }

    /// <summary>
    ///     Verifies that the FNV-1a hash is deterministic, distinct, and rejects blank input.
    /// </summary>
    [Fact]
    public void StableHash_is_deterministic_and_distinct()
    {
        SqliteIdentifier.StableHash("orders").Should().Be(SqliteIdentifier.StableHash("orders"));
        SqliteIdentifier.StableHash("orders").Should().NotBe(SqliteIdentifier.StableHash("inbox"));

        var blank = () => SqliteIdentifier.StableHash("  ");
        blank.Should().Throw<ArgumentException>();
    }

    /// <summary>
    ///     Verifies that a table reference quotes its name as one SQLite identifier, including dotted names.
    /// </summary>
    [Fact]
    public void TableReference_exposes_unquoted_and_qualified_names()
    {
        var table = SqliteTableReference.Create("app.inbox_messages");

        table.TableName.Should().Be("app.inbox_messages");
        table.QuotedName.Should().Be("\"app.inbox_messages\"");
    }

    /// <summary>
    ///     Verifies that table references read store and metadata table names from options.
    /// </summary>
    [Fact]
    public void TableReference_reads_names_from_store_options()
    {
        var options = new IdentifierTestOptions
        {
            TableName = "litebus_outbox",
            MetadataTableName = "litebus_schema_versions"
        };

        SqliteTableReference.ForStore(options).QuotedName.Should().Be("\"litebus_outbox\"");
        SqliteTableReference.ForMetadata(options).QuotedName.Should().Be("\"litebus_schema_versions\"");
    }

    /// <summary>
    ///     Verifies that blank table names are rejected.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void TableReference_rejects_blank_table_names(string? tableName)
    {
        var action = () => SqliteTableReference.Create(tableName!);

        action.Should().Throw<ArgumentException>();
    }
}

/// <summary>
///     Supplies table names for table-reference tests.
/// </summary>
internal sealed class IdentifierTestOptions : ISqliteStoreTableOptions
{
    /// <inheritdoc />
    public string TableName { get; init; } = "test_table";

    /// <inheritdoc />
    public string MetadataTableName { get; init; } = "test_metadata";

    /// <inheritdoc />
    public ISqliteSchemaLogger? Logger => null;
}
