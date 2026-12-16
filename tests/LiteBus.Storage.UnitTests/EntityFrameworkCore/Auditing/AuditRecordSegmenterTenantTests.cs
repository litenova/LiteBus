using LiteBus.Auditing.Storage.EntityFrameworkCore;
using LiteBus.Auditing.Storage.Marten;

namespace LiteBus.Storage.UnitTests.EntityFrameworkCore.Auditing;

/// <summary>
///     Tests that the default EF Core and Marten segmenters scope segment keys by tenant when a record
///     carries one, so tenant listing and erasure cannot cross tenants inside one shared segment.
/// </summary>
public sealed class AuditRecordSegmenterTenantTests
{
    private static readonly DateTimeOffset OccurredAt = new(2026, 5, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void EfCore_segmenter_keeps_the_category_and_year_key_without_a_tenant()
    {
        var document = new EfCoreAuditRecord { Category = "orders", OccurredAt = OccurredAt };

        new EfCoreAuditRecordSegmenter().SegmentOf(document).Should().Be("orders/2026");
    }

    [Fact]
    public void EfCore_segmenter_scopes_the_key_by_tenant_when_present()
    {
        var first = new EfCoreAuditRecord { Category = "orders", OccurredAt = OccurredAt, TenantId = "tenant-a" };
        var second = new EfCoreAuditRecord { Category = "orders", OccurredAt = OccurredAt, TenantId = "tenant-b" };
        var again = new EfCoreAuditRecord { Category = "orders", OccurredAt = OccurredAt, TenantId = "tenant-a" };
        var segmenter = new EfCoreAuditRecordSegmenter();

        segmenter.SegmentOf(first).Should().Be("orders/2026/tenant-a");
        segmenter.SegmentOf(second).Should().Be("orders/2026/tenant-b");
        segmenter.SegmentOf(again).Should().Be(segmenter.SegmentOf(first));
    }

    [Fact]
    public void EfCore_segmenter_treats_a_whitespace_tenant_as_unscoped()
    {
        var document = new EfCoreAuditRecord { Category = "orders", OccurredAt = OccurredAt, TenantId = " " };

        new EfCoreAuditRecordSegmenter().SegmentOf(document).Should().Be("orders/2026");
    }

    [Fact]
    public void Marten_segmenter_keeps_the_category_and_year_key_without_a_tenant()
    {
        var document = new MartenAuditRecord { Category = "orders", OccurredAt = OccurredAt };

        new MartenAuditRecordSegmenter().SegmentOf(document).Should().Be("orders/2026");
    }

    [Fact]
    public void Marten_segmenter_scopes_the_key_by_tenant_when_present()
    {
        var first = new MartenAuditRecord { Category = "orders", OccurredAt = OccurredAt, TenantId = "tenant-a" };
        var second = new MartenAuditRecord { Category = "orders", OccurredAt = OccurredAt, TenantId = "tenant-b" };
        var segmenter = new MartenAuditRecordSegmenter();

        segmenter.SegmentOf(first).Should().Be("orders/2026/tenant-a");
        segmenter.SegmentOf(second).Should().Be("orders/2026/tenant-b");
        segmenter.SegmentOf(first).Should().NotBe(segmenter.SegmentOf(second));
    }

    [Fact]
    public void Segmenters_scope_uncategorized_records_by_tenant_too()
    {
        var efCore = new EfCoreAuditRecord { OccurredAt = OccurredAt, TenantId = "tenant-a" };
        var marten = new MartenAuditRecord { OccurredAt = OccurredAt, TenantId = "tenant-a" };

        new EfCoreAuditRecordSegmenter().SegmentOf(efCore).Should().Be("uncategorized/2026/tenant-a");
        new MartenAuditRecordSegmenter().SegmentOf(marten).Should().Be("uncategorized/2026/tenant-a");
    }
}
