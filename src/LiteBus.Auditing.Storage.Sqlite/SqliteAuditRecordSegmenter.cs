using System;
using System.Collections.Generic;
using System.Globalization;
using LiteBus.Auditing.Abstractions;

namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     Assigns a <see cref="SqliteAuditRecord" /> to the segment for its category and year.
/// </summary>
/// <remarks>
///     The default segmenter the SQLite audit store registers: a record lands in <c>{category}/{year}</c>, and a
///     record without a category lands in the <c>uncategorized</c> segment for its year, so the selector never
///     returns a blank segment. Segments open without a genesis document. The described segment metadata carries
///     the record tenant and the <c>category</c> and <c>year</c> attributes, so listing, expiry, and erasure can
///     select segments without parsing keys.
/// </remarks>
public sealed class SqliteAuditRecordSegmenter : IAuditSegmenter<SqliteAuditRecord>
{
    /// <summary>
    ///     The category reported for a record that carries none, so the default segment stays stable.
    /// </summary>
    private const string UncategorizedCategory = "uncategorized";

    /// <inheritdoc />
    public string SegmentOf(SqliteAuditRecord document)
    {
        ArgumentNullException.ThrowIfNull(document);

        return string.Concat(
            CategoryOf(document),
            "/",
            document.OccurredAt.Year.ToString(CultureInfo.InvariantCulture));
    }

    /// <inheritdoc />
    public SqliteAuditRecord? CreateGenesis(string segment, SqliteAuditRecord first)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(segment);
        ArgumentNullException.ThrowIfNull(first);

        return null;
    }

    /// <inheritdoc />
    public AuditSegmentInfo DescribeSegment(string segment, SqliteAuditRecord first)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(segment);
        ArgumentNullException.ThrowIfNull(first);

        var category = CategoryOf(first);

        return new AuditSegmentInfo(
            segment,
            string.IsNullOrWhiteSpace(first.TenantId) ? null : first.TenantId,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["category"] = category,
                ["year"] = first.OccurredAt.Year.ToString(CultureInfo.InvariantCulture)
            },
            first.OccurredAt);
    }

    /// <summary>
    ///     Returns the category a document segments by, reporting the fallback for a record that carries none.
    /// </summary>
    /// <param name="document">The document about to be appended.</param>
    /// <returns>The category used in the segment key and the segment attributes.</returns>
    private static string CategoryOf(SqliteAuditRecord document)
    {
        return string.IsNullOrWhiteSpace(document.Category) ? UncategorizedCategory : document.Category;
    }
}
