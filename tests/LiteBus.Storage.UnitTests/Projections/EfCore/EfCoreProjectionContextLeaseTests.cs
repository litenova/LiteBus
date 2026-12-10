using LiteBus.Projections.Storage.EntityFrameworkCore;
using LiteBus.Runtime.Abstractions.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.UnitTests;

/// <summary>
///     Verifies a projection context lease disposes its owning scope on resolution failure and after a failed dispose.
/// </summary>
public sealed class EfCoreProjectionContextLeaseTests
{
    /// <summary>
    ///     Confirms a scope whose context cannot be resolved is disposed before the failure surfaces.
    /// </summary>
    [Fact]
    public async Task FromScopeFactory_WhenContextIsMissing_ShouldDisposeScopeAndThrow()
    {
        var scopeFactory = new RecordingScopeFactory(new ServiceCollection().BuildServiceProvider());

        var act = () => EfCoreProjectionContextLease<LeaseDbContext>.FromScopeFactory(scopeFactory)(CancellationToken.None);

        await act.Should().ThrowAsync<LiteBusDependencyResolutionException>().ConfigureAwait(false);
        scopeFactory.LastScope!.Disposed.Should().BeTrue();
    }

    /// <summary>
    ///     Confirms disposing a lease still disposes the owning scope when the context dispose fails.
    /// </summary>
    [Fact]
    public async Task DisposeAsync_WhenContextDisposeThrows_ShouldStillDisposeScope()
    {
        var scope = new RecordingScope(new ServiceCollection().BuildServiceProvider());
        var context = new ThrowingDisposeDbContext(
            new DbContextOptionsBuilder().UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options);
        var lease = new EfCoreProjectionContextLease<ThrowingDisposeDbContext>(context, scope);

        var act = async () => await lease.DisposeAsync().ConfigureAwait(false);

        await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
        scope.Disposed.Should().BeTrue();
    }

    private class LeaseDbContext : DbContext, IProjectionDbContext
    {
        public LeaseDbContext(DbContextOptions options)
            : base(options)
        {
        }

        public DbSet<ProjectionProcessedEventEntity> ProjectionProcessedEvents => Set<ProjectionProcessedEventEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.AddLiteBusProjectionModel();
        }
    }

    private sealed class ThrowingDisposeDbContext : LeaseDbContext
    {
        public ThrowingDisposeDbContext(DbContextOptions options)
            : base(options)
        {
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync().ConfigureAwait(false);
            throw new InvalidOperationException("Simulated context dispose failure.");
        }
    }

    private sealed class RecordingScopeFactory : IServiceScopeFactory
    {
        private readonly IServiceProvider serviceProvider;

        public RecordingScopeFactory(IServiceProvider serviceProvider)
        {
            this.serviceProvider = serviceProvider;
        }

        public RecordingScope? LastScope { get; private set; }

        public IServiceScope CreateScope()
        {
            LastScope = new RecordingScope(serviceProvider);
            return LastScope;
        }
    }

    private sealed class RecordingScope : IServiceScope
    {
        public RecordingScope(IServiceProvider serviceProvider)
        {
            ServiceProvider = serviceProvider;
        }

        public IServiceProvider ServiceProvider { get; }

        public bool Disposed { get; private set; }

        public void Dispose()
        {
            Disposed = true;
        }
    }
}
