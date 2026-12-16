using System;
using LiteBus.Auditing.Abstractions;
using System.Collections.Generic;
using System.Globalization;

namespace LiteBus.Auditing.Storage.Marten;

/// <summary>
///     Assigns a <see cref="MartenAuditRecord" /> to the segment for its category, year, and tenant.
/// </summary>
/// <remarks>
///     The default segmenter the Marten audit store registers: a record with a tenant lands in
///     <c>{category}/{year}/{tenant}</c>, so one tenant never shares a segment with another, and a record
///     without a tenant lands in <c>{category}/{year}</c> as before. A record without a category lands in the
///     <c>uncategorized</c> segment for its year, so the selector never returns a blank segment. Segments open
///     without a genesis document. The described segment metadata carries the record tenant and the
///     <c>category</c> and <c>year</c> attributes, so listing, expiry, and erasure can select segments without
///     parsing keys. Because the tenant is part of the key when present, the tenant described for a head
///     covers every document in the segment.
/// </remarks>
public sealed class MartenAuditRecordSegmenter : IAuditSegmenter<MartenAuditRecord>
{
    /// <summary>
    ///     The category reported for a record that carries none, so the default segment stays stable.
    /// </summary>
    private const string UncategorizedCategory = "uncategorized";

    /// <inheritdoc />
    public string SegmentOf(MartenAuditRecord document)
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
    public MartenAuditRecord? CreateGenesis(string segment, MartenAuditRecord first)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(segment);
        ArgumentNullException.ThrowIfNull(first);

        return null;
    }

    /// <inheritdoc />
    public AuditSegmentInfo DescribeSegment(string segment, MartenAuditRecord first)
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
    ///     Returns the tenant a document segments by, or <see langword="null" /> when the record carries none.
    /// </summary>
    /// <param name="document">The document about to be appended.</param>
    /// <returns>The tenant used in the segment key, or <see langword="null" /> for an unscoped record.</returns>
    private static string? TenantOf(MartenAuditRecord document)
    {
        return string.IsNullOrWhiteSpace(document.TenantId) ? null : document.TenantId;
    }

    /// <summary>
    ///     Returns the category a document segments by, reporting the fallback for a record that carries none.
    /// </summary>
    /// <param name="document">The document about to be appended.</param>
    /// <returns>The category used in the segment key and the segment attributes.</returns>
    private static string CategoryOf(MartenAuditRecord document)
    {
        return string.IsNullOrWhiteSpace(document.Category) ? UncategorizedCategory : document.Category;
    }
}
