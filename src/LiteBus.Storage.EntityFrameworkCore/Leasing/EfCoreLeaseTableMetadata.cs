namespace LiteBus.Storage.EntityFrameworkCore.Leasing;

/// <summary>
///     Supplies inbox and outbox column metadata used by raw lease SQL builders.
/// </summary>
internal static class EfCoreLeaseTableMetadata
{
    internal static string GetIdColumn(EfCoreLeaseComponent component)
    {
        _ = component;
        return "message_id";
    }

    internal static string GetTableAlias(EfCoreLeaseComponent component)
    {
        return component == EfCoreLeaseComponent.Inbox ? "inbox" : "outbox";
    }

    internal static string GetCreatedAtIndexName(EfCoreLeaseComponent component)
    {
        return component == EfCoreLeaseComponent.Inbox
            ? "IX_LiteBus_Inbox_CreatedAt"
            : "IX_LiteBus_Outbox_CreatedAt";
    }
}
