using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.EntityFrameworkCore.Stores;

/// <summary>
///     Detects whether the active Entity Framework Core provider supports relational bulk update APIs.
/// </summary>
internal static class EfCoreBulkUpdateCapabilities
{
    internal static bool SupportsExecuteUpdate(DbContext dbContext)
    {
        var provider = EfCoreProviderResolver.ResolveProviderName(dbContext.Database.ProviderName);
        return provider is not EfCoreStorageProvider.InMemory and not EfCoreStorageProvider.Sqlite;
    }
}
