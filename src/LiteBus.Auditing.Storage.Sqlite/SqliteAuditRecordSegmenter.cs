using System;
using System.Collections.Generic;
using System.Globalization;
using LiteBus.Auditing.Abstractions;

namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     Assigns a <see cref="SqliteAuditRecord" /> to the segment for its category, year, and tenant.
/// </summary>
/// <remarks>
///     The default segmenter the SQLite audit store registers: a record with a tenant lands in
///     <c>{category}/{year}/{tenant}</c>, so one tenant never shares a segment with another, and a record
///     without a tenant lands in <c>{category}/{year}</c> as before. A record without a category lands in the
///     <c>uncategorized</c> segment for its year, so the selector never returns a blank segment. Segments open
///     without a genesis document. The described segment metadata carries the record tenant and the
///     <c>category</c> and <c>year</c> attributes, so listing, expiry, and erasure can select segments without
///     parsing keys. Because the tenant is part of the key when present, the tenant described for a head
///     covers every document in the segment.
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

        var categoryAndYear = string.Concat(
            CategoryOf(document),
            "/",
            document.OccurredAt.Year.ToString(CultureInfo.InvariantCulture));

        return TenantOf(document) is { } tenantId
            ? string.Concat(categoryAndYear, "/", tenantId)
            : categoryAndYear;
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
            TenantOf(first),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["category"] = category,
                ["year"] = first.OccurredAt.Year.ToString(CultureInfo.InvariantCulture)
            },
            first.OccurredAt);
    }

    /// <summary>
    ///     Returns the tenant a document segments by, or <see langword="null" /> when the record carries none.
    /// </summary>
    /// <param name="document">The document about to be appended.</param>
    /// <returns>The tenant used in the segment key, or <see langword="null" /> for an unscoped record.</returns>
    private static string? TenantOf(SqliteAuditRecord document)
    {
        return string.IsNullOrWhiteSpace(document.TenantId) ? null : document.TenantId;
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
