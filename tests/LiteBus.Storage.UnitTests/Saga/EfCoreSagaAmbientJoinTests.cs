using LiteBus.Messaging;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.UnitTests.Saga;

/// <summary>
///     Verifies the Entity Framework Core saga store joins the scoped context transaction when one is open.
/// </summary>
public sealed class EfCoreSagaAmbientJoinTests : IAsyncLifetime, IDisposable
{
    /// <summary>
    ///     The shared in-memory connection owned by the test.
    /// </summary>
    private SqliteConnection? _connection;

    /// <summary>
    ///     The scoped application context that owns the ambient transaction.
    /// </summary>
    private AmbientSagaDbContext? _ambientContext;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync().ConfigureAwait(false);

        _ambientContext = new AmbientSagaDbContext(
            new DbContextOptionsBuilder<AmbientSagaDbContext>().UseSqlite(_connection).Options,
            SagaStoreOptions());
        await _ambientContext.Database.EnsureCreatedAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        if (_ambientContext is not null)
        {
            await _ambientContext.DisposeAsync().ConfigureAwait(false);
            _ambientContext = null;
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
            _connection = null;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _ambientContext?.Dispose();
        _ambientContext = null;
        _connection?.Dispose();
        _connection = null;
    }

    /// <summary>
    ///     Verifies a save joins the open ambient transaction and rolls back with it.
    /// </summary>
    [Fact]
    public async Task SaveAsync_WhenAmbientTransactionIsOpen_ShouldJoinAndRollBackWithIt()
    {
        var factoryCalls = 0;
        var store = CreateStore(() =>
        {
            factoryCalls++;
            return Task.FromResult(CreateContext());
        });
        var correlation = new SagaCorrelation
        {
            CorrelationId = "order-ambient",
            SagaDefinitionId = "orders"
        };

        var transaction = await _ambientContext!.Database
            .BeginTransactionAsync().ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            await store.SaveAsync(
                SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 1 }, 0),
                CancellationToken.None).ConfigureAwait(false);

            factoryCalls.Should().Be(0);
            _ambientContext.SagaStates.Should().ContainSingle()
                .Which.CorrelationId.Should().Be("order-ambient");

            await transaction.RollbackAsync().ConfigureAwait(false);
        }

        var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);
        loaded.Should().BeNull();
    }

    /// <summary>
    ///     Verifies the factory supplies the operation context when no ambient transaction is open.
    /// </summary>
    [Fact]
    public async Task SaveAsync_WhenNoAmbientTransactionIsOpen_ShouldUseFactoryContext()
    {
        var factoryCalls = 0;
        var store = CreateStore(() =>
        {
            factoryCalls++;
            return Task.FromResult(CreateContext());
        });
        var correlation = new SagaCorrelation
        {
            CorrelationId = "order-factory",
            SagaDefinitionId = "orders"
        };

        await store.SaveAsync(
            SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 1 }, 0),
            CancellationToken.None).ConfigureAwait(false);

        factoryCalls.Should().Be(1);

        var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);
        loaded.Should().NotBeNull();
        loaded!.State.Step.Should().Be(1);
        loaded.Status.Should().Be(SagaStatus.Running);
    }

    private EfCoreSagaStore<AmbientSagaDbContext> CreateStore(Func<Task<AmbientSagaDbContext>> factory)
    {
        return new EfCoreSagaStore<AmbientSagaDbContext>(
            _ => factory(),
            new SystemTextJsonMessageSerializer(),
            SagaStoreOptions(),
            ambientContext: _ambientContext);
    }

    private AmbientSagaDbContext CreateContext()
    {
        return new AmbientSagaDbContext(
            new DbContextOptionsBuilder<AmbientSagaDbContext>().UseSqlite(_connection!).Options,
            SagaStoreOptions());
    }

    private static EntityFrameworkCoreSagaStoreOptions SagaStoreOptions()
    {
        return new EntityFrameworkCoreSagaStoreOptions
        {
            TableName = "saga_states_ambient_tests",
            Provider = EfCoreStorageProvider.Sqlite
        };
    }

    private sealed class TestSagaState
    {
        public int Step { get; set; }
    }

    private sealed class AmbientSagaDbContext : DbContext, ISagaDbContext
    {
        private readonly EntityFrameworkCoreSagaStoreOptions _storeOptions;

        public AmbientSagaDbContext(
            DbContextOptions<AmbientSagaDbContext> options,
            EntityFrameworkCoreSagaStoreOptions storeOptions)
            : base(options)
        {
            _storeOptions = storeOptions;
        }

        public DbSet<SagaStateEntity> SagaStates => Set<SagaStateEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.AddLiteBusSagaModel(_storeOptions, EfCoreStorageProvider.Sqlite);
        }
    }
}
