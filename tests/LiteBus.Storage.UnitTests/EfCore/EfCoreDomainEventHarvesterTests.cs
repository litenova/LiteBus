using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.UnitTests.EfCore;

public sealed class EfCoreDomainEventHarvesterTests
{
    [Fact]
    public void Harvester_WithModifiedAggregate_ReturnsEventsAndClearsThem()
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<HarvestTestDbContext>();
        var order = new HarvestTestOrder();
        order.Raise(new OrderPlaced());
        context.Orders.Add(order);

        var collector = new RecordingCollector();
        Harvesters(scope).HarvestInto(collector);

        collector.Events.Should().ContainSingle().Which.Should().BeOfType<OrderPlaced>();
        order.DomainEvents.Should().BeEmpty();

        var second = new RecordingCollector();
        Harvesters(scope).HarvestInto(second);

        second.Events.Should().BeEmpty();
    }

    [Fact]
    public void Harvester_WithUnchangedTrackedAggregate_ReturnsItsEvents()
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<HarvestTestDbContext>();
        var order = new HarvestTestOrder();
        context.Orders.Add(order);
        context.SaveChanges();
        order.Raise(new OrderPlaced());

        var collector = new RecordingCollector();
        Harvesters(scope).HarvestInto(collector);

        collector.Events.Should().ContainSingle().Which.Should().BeOfType<OrderPlaced>();
        order.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void Harvester_WithNoEvents_CollectsNothing()
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<HarvestTestDbContext>();
        context.Orders.Add(new HarvestTestOrder());

        var collector = new RecordingCollector();
        var act = () => Harvesters(scope).HarvestInto(collector);

        act.Should().NotThrow();
        collector.Events.Should().BeEmpty();
    }

    private static ServiceProvider CreateProvider()
    {
        var databaseName = Guid.NewGuid().ToString("N");

        return new ServiceCollection()
            .AddDbContext<HarvestTestDbContext>(options => options.UseInMemoryDatabase(databaseName))
            .AddDbContextFactory<HarvestTestDbContext>(options => options.UseInMemoryDatabase(databaseName))
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddOutbox(outbox => outbox.HarvestEfCoreDomainEvents<HarvestTestDbContext>());
            })
            .BuildServiceProvider();
    }

    private static IDomainEventHarvester Harvesters(IServiceScope scope)
    {
        return scope.ServiceProvider.GetServices<IDomainEventHarvester>().Single();
    }

    private sealed record OrderPlaced;

    private sealed class HarvestTestOrder : IHasDomainEvents
    {
        private readonly List<object> _events = [];

        public Guid Id { get; init; } = Guid.NewGuid();

        public IReadOnlyCollection<object> DomainEvents => _events;

        public void Raise(object domainEvent)
        {
            _events.Add(domainEvent);
        }

        public void ClearDomainEvents()
        {
            _events.Clear();
        }
    }

    private sealed class HarvestTestDbContext : DbContext, IOutboxDbContext
    {
        public HarvestTestDbContext(DbContextOptions<HarvestTestDbContext> options)
            : base(options)
        {
        }

        public DbSet<OutboxMessageEntity> OutboxMessages => Set<OutboxMessageEntity>();

        public DbSet<HarvestTestOrder> Orders => Set<HarvestTestOrder>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.GetModelBuilderConfiguration();
            modelBuilder.Entity<HarvestTestOrder>().HasKey(order => order.Id);
        }
    }

    private sealed class RecordingCollector : IDomainEventCollector
    {
        public List<object> Events { get; } = [];

        public void Collect(object domainEvent)
        {
            Events.Add(domainEvent);
        }

        public IReadOnlyList<object> Drain()
        {
            var drained = Events.ToList();
            Events.Clear();
            return drained;
        }
    }
}
