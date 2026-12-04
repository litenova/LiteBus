using LiteBus.Saga.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace LiteBus.Storage.IntegrationTests.EntityFrameworkCore.Saga;

/// <summary>
///     Integration test database context that applies the durable saga model mapping.
/// </summary>
internal sealed class IntegrationSagaDbContext : DbContext, ISagaDbContext
{
    /// <summary>
    ///     The store options that control schema and table mapping.
    /// </summary>
    private readonly EntityFrameworkCoreSagaStoreOptions _storeOptions;

    /// <summary>
    ///     The storage provider used for model configuration.
    /// </summary>
    private readonly EfCoreStorageProvider _provider;

    /// <summary>
    ///     Initializes a new instance of the <see cref="IntegrationSagaDbContext" /> class.
    /// </summary>
    /// <param name="options">The context options.</param>
    /// <param name="storeOptions">The saga store options.</param>
    /// <param name="provider">The storage provider used for model configuration.</param>
    public IntegrationSagaDbContext(
        DbContextOptions<IntegrationSagaDbContext> options,
        EntityFrameworkCoreSagaStoreOptions storeOptions,
        EfCoreStorageProvider provider = EfCoreStorageProvider.Sqlite)
        : base(options)
    {
        _storeOptions = storeOptions;
        _provider = provider;
    }

    /// <inheritdoc />
    public DbSet<SagaStateEntity> SagaStates => Set<SagaStateEntity>();

    /// <summary>
    ///     Gets the provider and table names that isolate this context model in the Entity Framework Core model cache.
    /// </summary>
    internal (EfCoreStorageProvider Provider, string TableName) ModelKey => (_provider, _storeOptions.TableName);

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.AddLiteBusSagaModel(_storeOptions, _provider);
    }

    /// <summary>
    ///     Keys the Entity Framework Core model cache by provider and table name, so SQLite and in-memory contexts
    ///     build their own column mappings instead of reusing the first model built in the test process.
    /// </summary>
    internal sealed class ModelCacheKeyFactory : IModelCacheKeyFactory
    {
        /// <inheritdoc />
        public object Create(DbContext context, bool designTime)
        {
            return context is IntegrationSagaDbContext saga
                ? (context.GetType(), saga.ModelKey, designTime)
                : (context.GetType(), designTime);
        }
    }
}
