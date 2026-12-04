using LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace LiteBus.Storage.IntegrationTests.EntityFrameworkCore.Recurring;

/// <summary>
///     Integration test database context that applies the recurring lease and occurrence model mapping.
/// </summary>
internal sealed class IntegrationRecurringDbContext : DbContext, IRecurringDbContext
{
    /// <summary>
    ///     The store options that control schema and table mapping.
    /// </summary>
    private readonly EntityFrameworkCoreRecurringLeaseOptions _storeOptions;

    /// <summary>
    ///     The storage provider used for model configuration.
    /// </summary>
    private readonly EfCoreStorageProvider _provider;

    /// <summary>
    ///     Initializes a new instance of the <see cref="IntegrationRecurringDbContext" /> class.
    /// </summary>
    /// <param name="options">The context options.</param>
    /// <param name="storeOptions">The recurring lease options.</param>
    /// <param name="provider">The storage provider used for model configuration.</param>
    public IntegrationRecurringDbContext(
        DbContextOptions<IntegrationRecurringDbContext> options,
        EntityFrameworkCoreRecurringLeaseOptions storeOptions,
        EfCoreStorageProvider provider = EfCoreStorageProvider.Sqlite)
        : base(options)
    {
        _storeOptions = storeOptions;
        _provider = provider;
    }

    /// <inheritdoc />
    public DbSet<RecurringLeaseEntity> RecurringLeases => Set<RecurringLeaseEntity>();

    /// <inheritdoc />
    public DbSet<RecurringOccurrenceEntity> RecurringOccurrences => Set<RecurringOccurrenceEntity>();

    /// <summary>
    ///     Gets the provider and table names that isolate this context model in the Entity Framework Core model cache.
    /// </summary>
    internal (EfCoreStorageProvider Provider, string TableName, string OccurrenceTableName) ModelKey =>
        (_provider, _storeOptions.TableName, _storeOptions.OccurrenceTableName);

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.AddLiteBusRecurringModel(_storeOptions, _provider);
    }

    /// <summary>
    ///     Keys the Entity Framework Core model cache by provider and table names, so SQLite and in-memory contexts
    ///     build their own column mappings instead of reusing the first model built in the test process.
    /// </summary>
    internal sealed class ModelCacheKeyFactory : IModelCacheKeyFactory
    {
        /// <inheritdoc />
        public object Create(DbContext context, bool designTime)
        {
            return context is IntegrationRecurringDbContext recurring
                ? (context.GetType(), recurring.ModelKey, designTime)
                : (context.GetType(), designTime);
        }
    }
}
