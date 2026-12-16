using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Storage.EntityFrameworkCore.Startup;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using LiteBus.Outbox.Storage.EntityFrameworkCore;

namespace LiteBus.Storage.UnitTests.EntityFrameworkCore.Outbox;

public sealed class EfCoreOutboxStorageModuleTests
{
    [Fact]
    public void AddEfCoreOutboxStorage_ShouldRegisterSingleStoreInstanceForAllRoles()
    {
        var databaseName = Guid.NewGuid().ToString("N");

        var provider = new ServiceCollection()
            .AddDbContextFactory<ModuleTestOutboxDbContext>(options => options.UseInMemoryDatabase(databaseName))
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ =>
                {
                });

                registry.AddOutbox(outbox => outbox.UseEntityFrameworkCoreStorage(builder =>
                    builder.UseDbContext<ModuleTestOutboxDbContext>()));
            })
            .BuildServiceProvider();

        var store = provider.GetRequiredService<EfCoreOutboxStore>();
        provider.GetRequiredService<IOutboxStore>().Should().BeSameAs(store);
        provider.GetRequiredService<IOutboxLeaseStore>().Should().BeSameAs(store);
        provider.GetRequiredService<IOutboxStateWriter>().Should().BeSameAs(store);
        provider.GetRequiredService<IOutboxDeadLetterStore>().Should().BeSameAs(store);
        provider.GetRequiredService<IOutboxRetentionStore>().Should().BeSameAs(store);
        provider.GetRequiredService<IOutboxDiagnosticsStore>().Should().BeSameAs(store);
    }

    [Fact]
    public void AddEfCoreOutboxStorage_WithEnforceTransactionalSetupWithoutInterceptor_ShouldThrowOnBuild()
    {
        var act = () =>
            new ServiceCollection()
                .AddDbContextFactory<ModuleTestOutboxDbContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString("N")))
                .AddLiteBus(registry =>
                {
                    registry.AddMessaging(_ =>
                    {
                    });

                    registry.AddOutbox(outbox => outbox.UseEntityFrameworkCoreStorage(builder =>
                        builder
                            .UseDbContext<ModuleTestOutboxDbContext>()
                            .EnforceTransactionalSetup()));
                })
                .BuildServiceProvider();

        act.Should().Throw<LiteBusConfigurationException>()
            .WithMessage("*EnforceTransactionalSetup*EnableSaveChangesInterceptor*AddLiteBusOutboxInterceptor*");
    }

    /// <summary>
    ///     Confirms the startup check accepts a factory-only registration, which is how the outbox store
    ///     resolves contexts for its operations.
    /// </summary>
    [Fact]
    public async Task StartupCheck_with_factory_only_registration_should_pass()
    {
        await using var provider = new ServiceCollection()
            .AddDbContextFactory<ModuleTestOutboxDbContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString("N")))
            .BuildServiceProvider();

        var check = new EfCoreOutboxDbContextStartupCheck<ModuleTestOutboxDbContext>(provider);

        await check.RunAsync(default).ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms the startup check still accepts a scoped-context-only registration for transactional writers.
    /// </summary>
    [Fact]
    public async Task StartupCheck_with_scoped_context_only_registration_should_pass()
    {
        await using var provider = new ServiceCollection()
            .AddDbContext<ModuleTestOutboxDbContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString("N")))
            .BuildServiceProvider();

        var check = new EfCoreOutboxDbContextStartupCheck<ModuleTestOutboxDbContext>(provider);

        await check.RunAsync(default).ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms the startup check fails when neither registration exists and names both registration calls.
    /// </summary>
    [Fact]
    public async Task StartupCheck_with_no_registration_should_throw_naming_both_registrations()
    {
        await using var provider = new ServiceCollection().BuildServiceProvider();
        var check = new EfCoreOutboxDbContextStartupCheck<ModuleTestOutboxDbContext>(provider);

        var act = () => check.RunAsync(default);

        await act.Should().ThrowAsync<DurableStorageConfigurationException>()
            .WithMessage("*AddDbContext<ModuleTestOutboxDbContext>*AddDbContextFactory<ModuleTestOutboxDbContext>*")
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms the module passes the registered <see cref="TimeProvider" /> to the store, so leasing follows
    ///     the explicit clock instead of the skewed request timestamp.
    /// </summary>
    [Fact]
    public async Task AddEfCoreOutboxStorage_with_time_provider_should_resolve_explicit_clock_in_store()
    {
        var clockNow = new DateTimeOffset(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var clock = new ManualTimeProvider(clockNow);

        var provider = new ServiceCollection()
            .AddDbContextFactory<ModuleTestOutboxDbContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString("N")))
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(messaging => messaging.UseTimeProvider(clock));

                registry.AddOutbox(outbox => outbox.UseEntityFrameworkCoreStorage(builder =>
                    builder.UseDbContext<ModuleTestOutboxDbContext>()));
            })
            .BuildServiceProvider();

        var store = provider.GetRequiredService<EfCoreOutboxStore>();
        var messageId = Guid.NewGuid();

        await store.AddAsync(new OutboxEnvelope
        {
            Id = messageId,
            ContractName = "tests.events.module-clock",
            ContractVersion = 1,
            Payload = "{}",
            CreatedAt = clockNow.AddHours(-1),
            VisibleAfter = clockNow.AddHours(1),
            Status = OutboxStatus.Pending,
            AttemptCount = 0
        }).ConfigureAwait(false);

        var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "module-worker",
            Now = clockNow.AddYears(10),
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        leased.Should().BeEmpty();

        clock.Advance(TimeSpan.FromHours(2));

        var leasedAfterAdvance = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "module-worker",
            Now = clockNow,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        leasedAfterAdvance.Should().ContainSingle(envelope => envelope.Id == messageId);
        leasedAfterAdvance[0].LeaseExpiresAt.Should().Be(clockNow.AddHours(2).AddMinutes(5));
    }

    /// <summary>
    ///     Minimal outbox database context for module registration tests.
    /// </summary>
    private sealed class ModuleTestOutboxDbContext : DbContext, IOutboxDbContext
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="ModuleTestOutboxDbContext" /> class.
        /// </summary>
        /// <param name="options">The context options.</param>
        public ModuleTestOutboxDbContext(DbContextOptions<ModuleTestOutboxDbContext> options)
            : base(options)
        {
        }

        /// <inheritdoc />
        public DbSet<OutboxMessageEntity> OutboxMessages => Set<OutboxMessageEntity>();

        /// <inheritdoc />
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.GetModelBuilderConfiguration();
        }
    }
}
