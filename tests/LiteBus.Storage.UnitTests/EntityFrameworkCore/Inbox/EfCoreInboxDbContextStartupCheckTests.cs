using LiteBus.Inbox.Storage.EntityFrameworkCore;
using LiteBus.Inbox.Storage.EntityFrameworkCore.Startup;
using LiteBus.Runtime.Abstractions.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.UnitTests.EntityFrameworkCore.Inbox;

/// <summary>
///     Verifies the EF Core inbox startup check requires the context factory and, for transactional setup, the
///     save-changes interceptor attached to the context options.
/// </summary>
public sealed class EfCoreInboxDbContextStartupCheckTests
{
    /// <summary>
    ///     Confirms a scoped context registration without a factory fails startup naming the factory registration.
    /// </summary>
    [Fact]
    public async Task RunAsync_WithScopedOnlyRegistration_ShouldThrowNamingAddDbContextFactory()
    {
        using var provider = new ServiceCollection()
            .AddDbContext<ScopedOnlyInboxDbContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString("N")))
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ =>
                {
                });

                registry.AddInbox(inbox => inbox.UseEntityFrameworkCoreStorage(builder =>
                    builder.UseDbContext<ScopedOnlyInboxDbContext>()));
            })
            .BuildServiceProvider();

        var check = new EfCoreInboxDbContextStartupCheck<ScopedOnlyInboxDbContext>(provider);

        var act = async () => await check.RunAsync(CancellationToken.None).ConfigureAwait(false);

        var thrown = await act.Should().ThrowAsync<LiteBusConfigurationException>().ConfigureAwait(false);
        thrown.WithMessage("*AddDbContextFactory<ScopedOnlyInboxDbContext>*");
    }

    /// <summary>
    ///     Confirms enforced transactional setup fails startup when the interceptor is not attached to the context.
    /// </summary>
    [Fact]
    public async Task RunAsync_WithEnforcedTransactionalSetupWithoutAttachedInterceptor_ShouldThrowNamingAddLiteBusInboxInterceptor()
    {
        using var provider = new ServiceCollection()
            .AddDbContextFactory<TransactionalStartupInboxDbContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString("N")))
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ =>
                {
                });

                registry.AddInbox(inbox => inbox.UseEntityFrameworkCoreStorage(builder =>
                    builder
                        .UseDbContext<TransactionalStartupInboxDbContext>()
                        .EnableSaveChangesInterceptor()
                        .EnforceTransactionalSetup()));
            })
            .BuildServiceProvider();

        var check = new EfCoreInboxDbContextStartupCheck<TransactionalStartupInboxDbContext>(provider);

        var act = async () => await check.RunAsync(CancellationToken.None).ConfigureAwait(false);

        var thrown = await act.Should().ThrowAsync<LiteBusConfigurationException>().ConfigureAwait(false);
        thrown.WithMessage("*AddLiteBusInboxInterceptor*");
    }

    /// <summary>
    ///     Confirms enforced transactional setup completes when the dependency injection singleton interceptor is
    ///     attached to the context options.
    /// </summary>
    [Fact]
    public async Task RunAsync_WithEnforcedTransactionalSetupAndAttachedInterceptor_ShouldComplete()
    {
        using var provider = new ServiceCollection()
            .AddDbContextFactory<TransactionalStartupInboxDbContext>((serviceProvider, options) =>
            {
                options.UseInMemoryDatabase(Guid.NewGuid().ToString("N"));
                options.AddLiteBusInboxInterceptor(serviceProvider.GetRequiredService<LiteBusInboxSaveChangesInterceptor>());
            })
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ =>
                {
                });

                registry.AddInbox(inbox => inbox.UseEntityFrameworkCoreStorage(builder =>
                    builder
                        .UseDbContext<TransactionalStartupInboxDbContext>()
                        .EnableSaveChangesInterceptor()
                        .EnforceTransactionalSetup()));
            })
            .BuildServiceProvider();

        var check = new EfCoreInboxDbContextStartupCheck<TransactionalStartupInboxDbContext>(provider);

        await check.RunAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms enforced transactional setup fails startup when a separately constructed interceptor instance is
    ///     attached instead of the dependency injection singleton.
    /// </summary>
    [Fact]
    public async Task RunAsync_WithSeparateInterceptorInstanceAttached_ShouldThrowNamingAddLiteBusInboxInterceptor()
    {
        var interceptor = new LiteBusInboxSaveChangesInterceptor();

        using var provider = new ServiceCollection()
            .AddDbContextFactory<TransactionalStartupInboxDbContext>(options => options
                .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
                .AddLiteBusInboxInterceptor(interceptor))
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ =>
                {
                });

                registry.AddInbox(inbox => inbox.UseEntityFrameworkCoreStorage(builder =>
                    builder
                        .UseDbContext<TransactionalStartupInboxDbContext>()
                        .EnableSaveChangesInterceptor()
                        .EnforceTransactionalSetup()));
            })
            .BuildServiceProvider();

        var check = new EfCoreInboxDbContextStartupCheck<TransactionalStartupInboxDbContext>(provider);

        var act = async () => await check.RunAsync(CancellationToken.None).ConfigureAwait(false);

        var thrown = await act.Should().ThrowAsync<LiteBusConfigurationException>().ConfigureAwait(false);
        thrown.WithMessage("*singleton*AddLiteBusInboxInterceptor*");
    }

    /// <summary>
    ///     Confirms a non-transactional registration completes without an attached interceptor.
    /// </summary>
    [Fact]
    public async Task RunAsync_WithoutTransactionalSetup_ShouldComplete()
    {
        using var provider = new ServiceCollection()
            .AddDbContextFactory<ScopedOnlyInboxDbContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString("N")))
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ =>
                {
                });

                registry.AddInbox(inbox => inbox.UseEntityFrameworkCoreStorage(builder =>
                    builder.UseDbContext<ScopedOnlyInboxDbContext>()));
            })
            .BuildServiceProvider();

        var check = new EfCoreInboxDbContextStartupCheck<ScopedOnlyInboxDbContext>(provider);

        await check.RunAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    ///     Test context registered through the scoped-only path.
    /// </summary>
    private sealed class ScopedOnlyInboxDbContext : DbContext, IInboxDbContext
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="ScopedOnlyInboxDbContext" /> class.
        /// </summary>
        /// <param name="options">The context options.</param>
        public ScopedOnlyInboxDbContext(DbContextOptions<ScopedOnlyInboxDbContext> options)
            : base(options)
        {
        }

        /// <inheritdoc />
        public DbSet<InboxMessageEntity> InboxMessages => Set<InboxMessageEntity>();

        /// <inheritdoc />
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.GetModelBuilderConfiguration();
        }
    }

    /// <summary>
    ///     Test context registered through the factory path.
    /// </summary>
    private sealed class TransactionalStartupInboxDbContext : DbContext, IInboxDbContext
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="TransactionalStartupInboxDbContext" /> class.
        /// </summary>
        /// <param name="options">The context options.</param>
        public TransactionalStartupInboxDbContext(DbContextOptions<TransactionalStartupInboxDbContext> options)
            : base(options)
        {
        }

        /// <inheritdoc />
        public DbSet<InboxMessageEntity> InboxMessages => Set<InboxMessageEntity>();

        /// <inheritdoc />
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.GetModelBuilderConfiguration();
        }
    }
}
