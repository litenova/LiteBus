using LiteBus.Auditing.Storage.PostgreSql;

namespace LiteBus.Storage.UnitTests.PostgreSql.Auditing;

/// <summary>
///     Verifies that <see cref="PostgreSqlAuditRecordSegmenter" /> scopes segment keys by tenant when a record
///     carries one and keeps <c>{category}/{year}</c> for unscoped records.
/// </summary>
public sealed class PostgreSqlAuditRecordSegmenterTests
{
    /// <summary>
    ///     Gets the UTC occurrence instant shared across segmenter tests.
    /// </summary>
    private static readonly DateTimeOffset OccurredAt = new(2026, 5, 4, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    ///     Verifies that a record without a tenant lands in <c>{category}/{year}</c>.
    /// </summary>
    [Fact]
    public void SegmentOf_WhenTenantIsAbsent_ShouldKeepCategoryAndYear()
    {
        var document = new PostgreSqlAuditRecord { Category = "orders", OccurredAt = OccurredAt };

        new PostgreSqlAuditRecordSegmenter().SegmentOf(document).Should().Be("orders/2026");
    }

    /// <summary>
    ///     Verifies that a whitespace-only tenant is treated as unscoped.
    /// </summary>
    [Fact]
    public void SegmentOf_WhenTenantIsWhitespace_ShouldKeepCategoryAndYear()
    {
        var document = new PostgreSqlAuditRecord { Category = "orders", OccurredAt = OccurredAt, TenantId = "   " };

        new PostgreSqlAuditRecordSegmenter().SegmentOf(document).Should().Be("orders/2026");
    }

    /// <summary>
    ///     Verifies that distinct tenants receive distinct segment keys while repeats for one tenant match.
    /// </summary>
    [Fact]
    public void SegmentOf_WhenTenantIsPresent_ShouldScopeByTenant()
    {
        var first = new PostgreSqlAuditRecord { Category = "orders", OccurredAt = OccurredAt, TenantId = "tenant-a" };
        var second = new PostgreSqlAuditRecord { Category = "orders", OccurredAt = OccurredAt, TenantId = "tenant-b" };
        var repeat = new PostgreSqlAuditRecord { Category = "orders", OccurredAt = OccurredAt, TenantId = "tenant-a" };
        var segmenter = new PostgreSqlAuditRecordSegmenter();

        segmenter.SegmentOf(first).Should().Be("orders/2026/tenant-a");
        segmenter.SegmentOf(second).Should().Be("orders/2026/tenant-b");
        segmenter.SegmentOf(first).Should().NotBe(segmenter.SegmentOf(second));
        segmenter.SegmentOf(repeat).Should().Be(segmenter.SegmentOf(first));
    }

    /// <summary>
    ///     Verifies that an uncategorized record with a tenant lands in <c>uncategorized/{year}/{tenant}</c>.
    /// </summary>
    [Fact]
    public void SegmentOf_WhenCategoryIsMissingAndTenantIsPresent_ShouldUseUncategorizedWithTenant()
    {
        var document = new PostgreSqlAuditRecord { OccurredAt = OccurredAt, TenantId = "tenant-a" };

        new PostgreSqlAuditRecordSegmenter().SegmentOf(document).Should().Be("uncategorized/2026/tenant-a");
    }

    /// <summary>
    ///     Verifies that describing a segment preserves its key, tenant, and category/year attributes.
    /// </summary>
    [Fact]
    public void DescribeSegment_WhenTenantIsPresent_ShouldPreserveTenantAndAttributes()
    {
        var document = new PostgreSqlAuditRecord { Category = "orders", OccurredAt = OccurredAt, TenantId = "tenant-a" };
        var segmenter = new PostgreSqlAuditRecordSegmenter();
        var segment = segmenter.SegmentOf(document);

        var info = segmenter.DescribeSegment(segment, document);

        info.Key.Should().Be("orders/2026/tenant-a");
        info.TenantId.Should().Be("tenant-a");
        info.Attributes.Should().BeEquivalentTo(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["category"] = "orders",
                ["year"] = "2026"
            });
        info.OpenedAt.Should().Be(OccurredAt);
    }

    /// <summary>
    ///     Verifies that segmenter methods reject null arguments.
    /// </summary>
    [Fact]
    public void SegmentOf_WhenDocumentIsNull_ShouldThrow()
    {
        var act = () => new PostgreSqlAuditRecordSegmenter().SegmentOf(null!);

        act.Should().Throw<ArgumentNullException>();
    }
}
