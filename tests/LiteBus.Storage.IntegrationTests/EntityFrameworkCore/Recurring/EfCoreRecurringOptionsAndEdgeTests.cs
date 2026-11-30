using LiteBus.Commands;
using LiteBus.Commands.Recurring;
using LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace LiteBus.Storage.IntegrationTests.EntityFrameworkCore.Recurring;

/// <summary>
///     Covers options validation, model mapping, module registration, and lease and occurrence edge cases
///     for the Entity Framework Core recurring command stores.
/// </summary>
public sealed class EfCoreRecurringOptionsAndEdgeTests : IClassFixture<RecurringSqliteWalFixture>
{
    /// <summary>
    ///     The fixture that owns the isolated database file.
    /// </summary>
    private readonly RecurringSqliteWalFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreRecurringOptionsAndEdgeTests" /> class.
    /// </summary>
    /// <param name="fixture">The SQLite fixture.</param>
    public EfCoreRecurringOptionsAndEdgeTests(RecurringSqliteWalFixture fixture)
    {
        _fixture = fixture;
    }

    /// <summary>
    ///     Confirms the lease options carry the documented defaults.
    /// </summary>
    [Fact]
    public void Options_ShouldExposeDocumentedDefaults()
    {
        var options = new EntityFrameworkCoreRecurringLeaseOptions();

        options.TableName.Should().Be("litebus_recurring_leases");
        options.OccurrenceTableName.Should().Be("litebus_recurring_occurrences");
        options.LeaseDuration.Should().Be(TimeSpan.FromSeconds(30));
        options.RenewInterval.Should().BeNull();
        options.EffectiveRenewInterval.Should().Be(TimeSpan.FromSeconds(10));
        options.Provider.Should().BeNull();

        var act = () => options.Validate();

        act.Should().NotThrow();
    }

    /// <summary>
    ///     Confirms an explicit renewal interval replaces the derived third-of-duration default.
    /// </summary>
    [Fact]
    public void EffectiveRenewInterval_WithExplicitRenewInterval_ShouldReturnIt()
    {
        var options = new EntityFrameworkCoreRecurringLeaseOptions
        {
            LeaseDuration = TimeSpan.FromSeconds(30),
            RenewInterval = TimeSpan.FromSeconds(5)
        };

        options.EffectiveRenewInterval.Should().Be(TimeSpan.FromSeconds(5));

        var act = () => options.Validate();

        act.Should().NotThrow();
    }

    /// <summary>
    ///     Confirms a missing lease table name fails options validation.
    /// </summary>
    /// <param name="tableName">The invalid lease table name.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_WithMissingLeaseTableName_ShouldThrowArgumentException(string? tableName)
    {
        var options = new EntityFrameworkCoreRecurringLeaseOptions
        {
            TableName = tableName!
        };

        var act = () => options.Validate();

        act.Should().Throw<ArgumentException>();
    }

    /// <summary>
    ///     Confirms a missing occurrence table name fails options validation.
    /// </summary>
    /// <param name="tableName">The invalid occurrence table name.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_WithMissingOccurrenceTableName_ShouldThrowArgumentException(string? tableName)
    {
        var options = new EntityFrameworkCoreRecurringLeaseOptions
        {
            OccurrenceTableName = tableName!
        };

        var act = () => options.Validate();

        act.Should().Throw<ArgumentException>();
    }

    /// <summary>
    ///     Confirms a zero or negative lease duration fails options validation.
    /// </summary>
    /// <param name="ticks">The invalid lease duration in ticks.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_WithNonPositiveLeaseDuration_ShouldThrowArgumentOutOfRangeException(long ticks)
    {
        var options = new EntityFrameworkCoreRecurringLeaseOptions
        {
            LeaseDuration = TimeSpan.FromTicks(ticks)
        };

        var act = () => options.Validate();

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    ///     Confirms a zero or negative renewal interval fails options validation.
    /// </summary>
    /// <param name="seconds">The invalid renewal interval in seconds.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Validate_WithNonPositiveRenewInterval_ShouldThrowArgumentOutOfRangeException(int seconds)
    {
        var options = new EntityFrameworkCoreRecurringLeaseOptions
        {
            RenewInterval = TimeSpan.FromSeconds(seconds)
        };

        var act = () => options.Validate();

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    ///     Confirms a renewal interval at or above the lease duration fails options validation.
    /// </summary>
    /// <param name="seconds">The invalid renewal interval in seconds.</param>
    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    public void Validate_WithRenewIntervalAtOrAboveLeaseDuration_ShouldThrowArgumentOutOfRangeException(int seconds)
    {
        var options = new EntityFrameworkCoreRecurringLeaseOptions
        {
            LeaseDuration = TimeSpan.FromSeconds(30),
            RenewInterval = TimeSpan.FromSeconds(seconds)
        };

        var act = () => options.Validate();

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    ///     Confirms a single-tick lease duration without an explicit renewal interval fails validation.
    /// </summary>
    [Fact]
    public void Validate_WithSingleTickLeaseDurationAndNoRenewInterval_ShouldThrowArgumentOutOfRangeException()
    {
        var options = new EntityFrameworkCoreRecurringLeaseOptions
        {
            LeaseDuration = TimeSpan.FromTicks(1)
        };

        var act = () => options.Validate();

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    ///     Confirms the lease entity starts with empty identifiers and default timestamps.
    /// </summary>
    [Fact]
    public void RecurringLeaseEntity_ShouldExposeEmptyDefaults()
    {
        var entity = new RecurringLeaseEntity();

        entity.LeaseName.Should().BeEmpty();
        entity.Holder.Should().BeEmpty();
        entity.AcquiredAt.Should().Be(default);
        entity.ExpiresAt.Should().Be(default);
        entity.RenewedAt.Should().Be(default);
    }

    /// <summary>
    ///     Confirms the occurrence entity starts with empty keys, no tenant, and default timestamps.
    /// </summary>
    [Fact]
    public void RecurringOccurrenceEntity_ShouldExposeEmptyDefaults()
    {
        var entity = new RecurringOccurrenceEntity();

        entity.OccurrenceKey.Should().BeEmpty();
        entity.LoopName.Should().BeEmpty();
        entity.TenantId.Should().BeNull();
        entity.ScheduledAt.Should().Be(default);
        entity.RecordedAt.Should().Be(default);
    }

    /// <summary>
    ///     Confirms the integration context exposes both recurring sets.
    /// </summary>
    [Fact]
    public void RecurringDbContext_ShouldExposeLeaseAndOccurrenceSets()
    {
        using var context = CreateInMemoryContext(
            "litebus-ef-edge-dbsets-" + Guid.NewGuid().ToString("N"),
            CreateInMemoryOptions());

        context.RecurringLeases.Should().NotBeNull();
        context.RecurringOccurrences.Should().NotBeNull();
    }

    /// <summary>
    ///     Confirms the model helper rejects a missing model builder.
    /// </summary>
    [Fact]
    public void AddLiteBusRecurringModel_WithNullBuilder_ShouldThrowArgumentNullException()
    {
        ModelBuilder nullBuilder = null!;

        Action act = () => nullBuilder.AddLiteBusRecurringModel();

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Confirms the lease entity maps to the configured table with the documented key, columns, and SQLite tick encoding.
    /// </summary>
    [Fact]
    public void LeaseModel_WithSqliteProvider_ShouldMapTableKeyColumnsAndTicks()
    {
        var options = CreateSqliteOptions("edge_leases", "edge_occurrences");
        using var context = _fixture.CreateContext(options);

        var entityType = context.Model.FindEntityType(typeof(RecurringLeaseEntity));
        entityType.Should().NotBeNull();
        entityType!.GetTableName().Should().Be("edge_leases");
        entityType.GetSchema().Should().BeNull();
        entityType.FindPrimaryKey()!.Properties.Select(static property => property.Name).Should().Equal(["LeaseName"]);

        entityType.FindProperty(nameof(RecurringLeaseEntity.LeaseName))!.GetColumnName().Should().Be("lease_name");
        entityType.FindProperty(nameof(RecurringLeaseEntity.LeaseName))!.GetMaxLength().Should().Be(450);
        entityType.FindProperty(nameof(RecurringLeaseEntity.LeaseName))!.IsNullable.Should().BeFalse();
        entityType.FindProperty(nameof(RecurringLeaseEntity.Holder))!.GetColumnName().Should().Be("holder");
        entityType.FindProperty(nameof(RecurringLeaseEntity.Holder))!.GetMaxLength().Should().Be(256);
        entityType.FindProperty(nameof(RecurringLeaseEntity.Holder))!.IsNullable.Should().BeFalse();
        entityType.FindProperty(nameof(RecurringLeaseEntity.AcquiredAt))!.GetColumnName().Should().Be("acquired_at");
        entityType.FindProperty(nameof(RecurringLeaseEntity.ExpiresAt))!.GetColumnName().Should().Be("expires_at");
        entityType.FindProperty(nameof(RecurringLeaseEntity.RenewedAt))!.GetColumnName().Should().Be("renewed_at");
        entityType.FindProperty(nameof(RecurringLeaseEntity.ExpiresAt))!.GetValueConverter()!.ProviderClrType
            .Should().Be<long>();
    }

    /// <summary>
    ///     Confirms the occurrence entity maps to the configured table with the documented key, columns, and loop index.
    /// </summary>
    [Fact]
    public void OccurrenceModel_WithSqliteProvider_ShouldMapTableKeyColumnsAndIndex()
    {
        var options = CreateSqliteOptions("edge_leases", "edge_occurrences");
        using var context = _fixture.CreateContext(options);

        var entityType = context.Model.FindEntityType(typeof(RecurringOccurrenceEntity));
        entityType.Should().NotBeNull();
        entityType!.GetTableName().Should().Be("edge_occurrences");
        entityType.GetSchema().Should().BeNull();
        entityType.FindPrimaryKey()!.Properties.Select(static property => property.Name).Should().Equal(["OccurrenceKey"]);

        entityType.FindProperty(nameof(RecurringOccurrenceEntity.OccurrenceKey))!.GetColumnName().Should().Be("occurrence_key");
        entityType.FindProperty(nameof(RecurringOccurrenceEntity.OccurrenceKey))!.GetMaxLength().Should().Be(450);
        entityType.FindProperty(nameof(RecurringOccurrenceEntity.OccurrenceKey))!.IsNullable.Should().BeFalse();
        entityType.FindProperty(nameof(RecurringOccurrenceEntity.LoopName))!.GetColumnName().Should().Be("loop_name");
        entityType.FindProperty(nameof(RecurringOccurrenceEntity.LoopName))!.GetMaxLength().Should().Be(450);
        entityType.FindProperty(nameof(RecurringOccurrenceEntity.LoopName))!.IsNullable.Should().BeFalse();
        entityType.FindProperty(nameof(RecurringOccurrenceEntity.TenantId))!.GetColumnName().Should().Be("tenant_id");
        entityType.FindProperty(nameof(RecurringOccurrenceEntity.TenantId))!.GetMaxLength().Should().Be(256);
        entityType.FindProperty(nameof(RecurringOccurrenceEntity.TenantId))!.IsNullable.Should().BeTrue();
        entityType.FindProperty(nameof(RecurringOccurrenceEntity.ScheduledAt))!.GetColumnName().Should().Be("scheduled_at");
        entityType.FindProperty(nameof(RecurringOccurrenceEntity.RecordedAt))!.GetColumnName().Should().Be("recorded_at");

        var index = entityType.GetIndexes().Should().ContainSingle().Subject;
        index.Properties.Select(static property => property.Name).Should()
            .Equal(["LoopName", "TenantId", "ScheduledAt", "RecordedAt"]);
    }

    /// <summary>
    ///     Confirms the SQLite mapping ignores the schema name on both recurring tables.
    /// </summary>
    [Fact]
    public void LeaseModel_WithSqliteProviderAndSchemaName_ShouldIgnoreSchema()
    {
        var options = CreateSqliteOptions("edge_leases_schema", "edge_occurrences_schema", "edge_schema");
        using var context = _fixture.CreateContext(options);

        context.Model.FindEntityType(typeof(RecurringLeaseEntity))!.GetSchema().Should().BeNull();
        context.Model.FindEntityType(typeof(RecurringOccurrenceEntity))!.GetSchema().Should().BeNull();
    }

    /// <summary>
    ///     Confirms the SQL Server mapping keeps the schema name on both recurring tables without a database round trip.
    /// </summary>
    [Fact]
    public void LeaseModel_WithSqlServerProviderAndSchemaName_ShouldHonorSchema()
    {
        var options = new EntityFrameworkCoreRecurringLeaseOptions
        {
            TableName = "edge_leases_mssql",
            OccurrenceTableName = "edge_occurrences_mssql",
            SchemaName = "edge_schema",
            Provider = EfCoreStorageProvider.SqlServer
        };
        var builder = new DbContextOptionsBuilder<IntegrationRecurringDbContext>()
            .UseSqlServer("Server=localhost;Database=litebus_edge_fake;User Id=sa;Password=Passw0rd!;TrustServerCertificate=True;")
            .ReplaceService<IModelCacheKeyFactory, IntegrationRecurringDbContext.ModelCacheKeyFactory>();
        using var context = new IntegrationRecurringDbContext(builder.Options, options, EfCoreStorageProvider.SqlServer);

        context.Model.FindEntityType(typeof(RecurringLeaseEntity))!.GetSchema().Should().Be("edge_schema");
        context.Model.FindEntityType(typeof(RecurringLeaseEntity))!.GetTableName().Should().Be("edge_leases_mssql");
        context.Model.FindEntityType(typeof(RecurringOccurrenceEntity))!.GetSchema().Should().Be("edge_schema");
        context.Model.FindEntityType(typeof(RecurringOccurrenceEntity))!.GetTableName().Should().Be("edge_occurrences_mssql");
        context.Model.FindEntityType(typeof(RecurringLeaseEntity))!.FindProperty(nameof(RecurringLeaseEntity.ExpiresAt))!
            .GetValueConverter().Should().BeNull();
    }

    /// <summary>
    ///     Confirms the default options map both recurring tables to the documented names.
    /// </summary>
    [Fact]
    public void AddLiteBusRecurringModel_WithDefaults_ShouldMapDefaultTables()
    {
        var options = new EntityFrameworkCoreRecurringLeaseOptions
        {
            Provider = EfCoreStorageProvider.Sqlite
        };
        using var context = _fixture.CreateContext(options);

        context.Model.FindEntityType(typeof(RecurringLeaseEntity))!.GetTableName().Should().Be("litebus_recurring_leases");
        context.Model.FindEntityType(typeof(RecurringOccurrenceEntity))!.GetTableName().Should().Be("litebus_recurring_occurrences");
    }

    /// <summary>
    ///     Confirms the builder extension rejects a missing command module builder.
    /// </summary>
    [Fact]
    public void UseEntityFrameworkCoreRecurringLease_WithNullBuilder_ShouldThrowArgumentNullException()
    {
        CommandModuleBuilder builder = null!;

        Action act = () => builder.UseEntityFrameworkCoreRecurringLease<IntegrationRecurringDbContext>();

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Confirms the builder extension registers one recurring lease child module and returns the builder.
    /// </summary>
    [Fact]
    public void UseEntityFrameworkCoreRecurringLease_ShouldRegisterChildModuleAndReturnBuilder()
    {
        var builder = new CommandModuleBuilder();

        var result = builder.UseEntityFrameworkCoreRecurringLease<IntegrationRecurringDbContext>();

        result.Should().BeSameAs(builder);
        builder.CollectSubModules().Should().ContainSingle()
            .Which.Should().BeOfType<EfCoreRecurringLeaseModule<IntegrationRecurringDbContext>>();
    }

    /// <summary>
    ///     Confirms the builder extension applies the configure callback to the registered module options.
    /// </summary>
    [Fact]
    public void UseEntityFrameworkCoreRecurringLease_WithConfigure_ShouldApplyOptions()
    {
        var builder = new CommandModuleBuilder();

        builder.UseEntityFrameworkCoreRecurringLease<IntegrationRecurringDbContext>(options =>
        {
            options.TableName = "edge_configured_leases";
            options.LeaseDuration = TimeSpan.FromMinutes(2);
        });

        var module = builder.CollectSubModules().Should().ContainSingle().Subject
            .Should().BeOfType<EfCoreRecurringLeaseModule<IntegrationRecurringDbContext>>().Subject;
        var configuration = new FakeModuleConfiguration();
        module.Build(configuration);
        var registered = configuration.DependencyRegistry
            .Single(descriptor => descriptor.DependencyType == typeof(EntityFrameworkCoreRecurringLeaseOptions));
        var registeredOptions = registered.Instance.Should().BeOfType<EntityFrameworkCoreRecurringLeaseOptions>().Subject;
        registeredOptions.TableName.Should().Be("edge_configured_leases");
        registeredOptions.LeaseDuration.Should().Be(TimeSpan.FromMinutes(2));
    }

    /// <summary>
    ///     Confirms the builder extension validates the configured options before registering the module.
    /// </summary>
    [Fact]
    public void UseEntityFrameworkCoreRecurringLease_WithInvalidConfigure_ShouldThrowArgumentOutOfRangeException()
    {
        var builder = new CommandModuleBuilder();

        Action act = () => builder.UseEntityFrameworkCoreRecurringLease<IntegrationRecurringDbContext>(options =>
        {
            options.LeaseDuration = TimeSpan.Zero;
        });

        act.Should().Throw<ArgumentOutOfRangeException>();
        builder.CollectSubModules().Should().BeEmpty();
    }

    /// <summary>
    ///     Confirms the lease module rejects missing options.
    /// </summary>
    [Fact]
    public void LeaseModule_WithNullOptions_ShouldThrowArgumentNullException()
    {
        Action act = () => _ = new EfCoreRecurringLeaseModule<IntegrationRecurringDbContext>(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Confirms the lease module validates its options on construction.
    /// </summary>
    [Fact]
    public void LeaseModule_WithInvalidOptions_ShouldThrowArgumentOutOfRangeException()
    {
        var options = new EntityFrameworkCoreRecurringLeaseOptions
        {
            LeaseDuration = TimeSpan.Zero
        };

        Action act = () => _ = new EfCoreRecurringLeaseModule<IntegrationRecurringDbContext>(options);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    ///     Confirms the lease module build rejects a missing module configuration.
    /// </summary>
    [Fact]
    public void LeaseModuleBuild_WithNullConfiguration_ShouldThrowArgumentNullException()
    {
        var module = new EfCoreRecurringLeaseModule<IntegrationRecurringDbContext>(new EntityFrameworkCoreRecurringLeaseOptions());

        Action act = () => module.Build(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Confirms the lease module build registers the options instance with both singleton stores.
    /// </summary>
    [Fact]
    public void LeaseModuleBuild_ShouldRegisterOptionsLeaseAndOccurrenceStoreAsSingletons()
    {
        var options = new EntityFrameworkCoreRecurringLeaseOptions();
        var module = new EfCoreRecurringLeaseModule<IntegrationRecurringDbContext>(options);
        var configuration = new FakeModuleConfiguration();

        module.Build(configuration);

        var descriptors = configuration.DependencyRegistry.ToList();
        descriptors.Should().HaveCount(3);
        descriptors.Should().ContainSingle(descriptor =>
            descriptor.DependencyType == typeof(EntityFrameworkCoreRecurringLeaseOptions) &&
            ReferenceEquals(descriptor.Instance, options));
        var leaseDescriptor = descriptors.Should()
            .ContainSingle(descriptor => descriptor.DependencyType == typeof(IRecurringCommandLease)).Subject;
        leaseDescriptor.Lifetime.Should().Be(InstanceLifetime.Singleton);
        leaseDescriptor.Factory.Should().NotBeNull();
        var storeDescriptor = descriptors.Should()
            .ContainSingle(descriptor => descriptor.DependencyType == typeof(IRecurringOccurrenceStore)).Subject;
        storeDescriptor.Lifetime.Should().Be(InstanceLifetime.Singleton);
        storeDescriptor.Factory.Should().NotBeNull();
    }

    /// <summary>
    ///     Confirms the lease factory reports a missing context factory as a dependency resolution failure.
    /// </summary>
    [Fact]
    public void LeaseModuleBuild_WhenContextFactoryIsMissing_ShouldThrowDependencyResolutionException()
    {
        var configuration = BuildModuleWithOptions(new EntityFrameworkCoreRecurringLeaseOptions());
        var leaseDescriptor = configuration.DependencyRegistry
            .Single(descriptor => descriptor.DependencyType == typeof(IRecurringCommandLease));

        Action act = () => leaseDescriptor.Factory!.Invoke(new FakeServiceProvider());

        act.Should().Throw<LiteBusDependencyResolutionException>();
    }

    /// <summary>
    ///     Confirms the occurrence factory reports a missing context factory as a dependency resolution failure.
    /// </summary>
    [Fact]
    public void OccurrenceModuleFactory_WhenContextFactoryIsMissing_ShouldThrowDependencyResolutionException()
    {
        var configuration = BuildModuleWithOptions(new EntityFrameworkCoreRecurringLeaseOptions());
        var storeDescriptor = configuration.DependencyRegistry
            .Single(descriptor => descriptor.DependencyType == typeof(IRecurringOccurrenceStore));

        Action act = () => storeDescriptor.Factory!.Invoke(new FakeServiceProvider());

        act.Should().Throw<LiteBusDependencyResolutionException>();
    }

    /// <summary>
    ///     Confirms both module factories resolve working stores once a context factory is registered.
    /// </summary>
    [Fact]
    public void LeaseModuleBuild_WhenContextFactoryIsPresent_ShouldResolveLeaseAndStore()
    {
        var databaseName = "litebus-ef-edge-module-" + Guid.NewGuid().ToString("N");
        var storeOptions = CreateInMemoryOptions();
        var services = new FakeServiceProvider();
        services.Add(
            typeof(IDbContextFactory<IntegrationRecurringDbContext>),
            new FakeRecurringDbContextFactory(() => CreateInMemoryContext(databaseName, storeOptions)));
        var configuration = BuildModuleWithOptions(storeOptions);

        var lease = configuration.DependencyRegistry
            .Single(descriptor => descriptor.DependencyType == typeof(IRecurringCommandLease))
            .Factory!.Invoke(services);
        var store = configuration.DependencyRegistry
            .Single(descriptor => descriptor.DependencyType == typeof(IRecurringOccurrenceStore))
            .Factory!.Invoke(services);

        lease.Should().BeOfType<EfCoreRecurringCommandLease<IntegrationRecurringDbContext>>();
        store.Should().BeOfType<EfCoreRecurringOccurrenceStore<IntegrationRecurringDbContext>>();
    }

    /// <summary>
    ///     Confirms the lease rejects a missing Entity Framework context factory.
    /// </summary>
    [Fact]
    public void RecurringLease_WithNullDbContextFactory_ShouldThrowArgumentNullException()
    {
        Action act = () => _ = new EfCoreRecurringCommandLease<IntegrationRecurringDbContext>(
            (IDbContextFactory<IntegrationRecurringDbContext>) null!);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Confirms the lease rejects a missing context factory delegate.
    /// </summary>
    [Fact]
    public void RecurringLease_WithNullContextFunc_ShouldThrowArgumentNullException()
    {
        Action act = () => _ = new EfCoreRecurringCommandLease<IntegrationRecurringDbContext>(
            (Func<CancellationToken, Task<IntegrationRecurringDbContext>>) null!);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Confirms the lease validates its options on construction.
    /// </summary>
    [Fact]
    public void RecurringLease_WithInvalidOptions_ShouldThrowArgumentOutOfRangeException()
    {
        var databaseName = "litebus-ef-edge-lease-options-" + Guid.NewGuid().ToString("N");
        var options = new EntityFrameworkCoreRecurringLeaseOptions
        {
            LeaseDuration = TimeSpan.Zero
        };

        Action act = () => _ = new EfCoreRecurringCommandLease<IntegrationRecurringDbContext>(
            token => Task.FromResult(CreateInMemoryContext(databaseName, CreateInMemoryOptions())),
            options);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    ///     Confirms the lease acquisition rejects a missing lease name.
    /// </summary>
    /// <param name="leaseName">The invalid lease name.</param>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task TryAcquireAsync_WithMissingLeaseName_ShouldThrowArgumentException(string? leaseName)
    {
        var lease = CreateInMemoryLease(
            CreateInMemoryOptions(),
            "litebus-ef-edge-lease-guard-" + Guid.NewGuid().ToString("N"));

        var act = () => lease.TryAcquireAsync(leaseName!, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms an in-memory lease grants one holder, blocks a second holder, and is released on disposal.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task TryAcquireAsync_WithInMemoryProvider_ShouldGrantReleaseAndRegrant()
    {
        var databaseName = "litebus-ef-edge-lease-" + Guid.NewGuid().ToString("N");
        var options = CreateInMemoryOptions();
        var setup = CreateInMemoryContext(databaseName, options);
        await using (setup.ConfigureAwait(false))
        {
            await setup.Database.EnsureCreatedAsync().ConfigureAwait(false);
        }

        var first = CreateInMemoryLease(options, databaseName);
        var second = CreateInMemoryLease(options, databaseName);
        var leaseName = "edge-lease-" + Guid.NewGuid().ToString("N");

        var handle = await first.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
        handle.Should().NotBeNull();
        handle!.LeaseLost.CanBeCanceled.Should().BeTrue();
        handle!.LeaseLost.IsCancellationRequested.Should().BeFalse();

        await using (handle!.ConfigureAwait(false))
        {
            (await second.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false)).Should().BeNull();
        }

        var reacquired = await second.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
        reacquired.Should().NotBeNull();
        await using var configuredReacquired = reacquired!.ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms disposing a lease handle twice stays silent and still releases the lease.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task LeaseHandle_WhenDisposedTwice_ShouldNotThrow()
    {
        var databaseName = "litebus-ef-edge-lease-dispose-" + Guid.NewGuid().ToString("N");
        var options = CreateInMemoryOptions();
        var setup = CreateInMemoryContext(databaseName, options);
        await using (setup.ConfigureAwait(false))
        {
            await setup.Database.EnsureCreatedAsync().ConfigureAwait(false);
        }

        var lease = CreateInMemoryLease(options, databaseName);
        var leaseName = "edge-lease-dispose-" + Guid.NewGuid().ToString("N");
        var handle = await lease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
        handle.Should().NotBeNull();

        var act = async () =>
        {
            await handle!.DisposeAsync().ConfigureAwait(false);
            await handle!.DisposeAsync().ConfigureAwait(false);
        };

        await act.Should().NotThrowAsync().ConfigureAwait(false);

        var reacquired = await lease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
        reacquired.Should().NotBeNull();
        await using var configuredReacquired = reacquired!.ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms a second holder takes over an in-memory lease row whose expiration has passed.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task TryAcquireAsync_WithExpiredInMemoryLease_ShouldTakeOver()
    {
        var databaseName = "litebus-ef-edge-lease-expiry-" + Guid.NewGuid().ToString("N");
        var options = CreateInMemoryOptions();
        var setup = CreateInMemoryContext(databaseName, options);
        await using (setup.ConfigureAwait(false))
        {
            await setup.Database.EnsureCreatedAsync().ConfigureAwait(false);
        }

        var first = CreateInMemoryLease(options, databaseName);
        var second = CreateInMemoryLease(options, databaseName);
        var leaseName = "edge-lease-expiry-" + Guid.NewGuid().ToString("N");
        var handle = await first.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
        handle.Should().NotBeNull();

        await using (handle!.ConfigureAwait(false))
        {
            var expireContext = CreateInMemoryContext(databaseName, options);
            await using (expireContext.ConfigureAwait(false))
            {
                var row = await expireContext.RecurringLeases
                    .SingleAsync(lease => lease.LeaseName == leaseName, CancellationToken.None)
                    .ConfigureAwait(false);
                row.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-5);
                await expireContext.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            }

            var takenOver = await second.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
            takenOver.Should().NotBeNull();
            await using var configuredTakenOver = takenOver!.ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Confirms the handle signals lease loss when another holder steals the in-memory lease row.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task LeaseHandle_WhenInMemoryLeaseIsStolen_ShouldCancelLeaseLost()
    {
        var databaseName = "litebus-ef-edge-lease-stolen-" + Guid.NewGuid().ToString("N");
        var options = CreateInMemoryOptions();
        options.LeaseDuration = TimeSpan.FromSeconds(30);
        options.RenewInterval = TimeSpan.FromMilliseconds(100);
        var setup = CreateInMemoryContext(databaseName, options);
        await using (setup.ConfigureAwait(false))
        {
            await setup.Database.EnsureCreatedAsync().ConfigureAwait(false);
        }

        var lease = CreateInMemoryLease(options, databaseName);
        var leaseName = "edge-lease-stolen-" + Guid.NewGuid().ToString("N");
        var handle = await lease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
        handle.Should().NotBeNull();

        var thief = CreateInMemoryContext(databaseName, options);
        await using (thief.ConfigureAwait(false))
        {
            var row = await thief.RecurringLeases
                .SingleAsync(entry => entry.LeaseName == leaseName, CancellationToken.None)
                .ConfigureAwait(false);
            row.Holder = "edge-thief";
            row.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5);
            await thief.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!handle!.LeaseLost.IsCancellationRequested)
        {
            await Task.Delay(50, timeout.Token).ConfigureAwait(false);
        }

        handle!.LeaseLost.IsCancellationRequested.Should().BeTrue();

        await using var configuredHandle = handle!.ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms the background renewal loop extends an in-memory lease while the handle is held.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task LeaseHandle_WithInMemoryProvider_ShouldRenewLease()
    {
        var databaseName = "litebus-ef-edge-lease-renew-" + Guid.NewGuid().ToString("N");
        var options = CreateInMemoryOptions();
        options.LeaseDuration = TimeSpan.FromSeconds(30);
        options.RenewInterval = TimeSpan.FromMilliseconds(100);
        var setup = CreateInMemoryContext(databaseName, options);
        await using (setup.ConfigureAwait(false))
        {
            await setup.Database.EnsureCreatedAsync().ConfigureAwait(false);
        }

        var lease = CreateInMemoryLease(options, databaseName);
        var leaseName = "edge-lease-renew-" + Guid.NewGuid().ToString("N");
        var handle = await lease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
        handle.Should().NotBeNull();

        var initial = await ReadLeaseRenewedAtAsync(databaseName, options, leaseName).ConfigureAwait(false);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var renewed = initial;
        while (renewed <= initial)
        {
            await Task.Delay(50, timeout.Token).ConfigureAwait(false);
            renewed = await ReadLeaseRenewedAtAsync(databaseName, options, leaseName).ConfigureAwait(false);
        }

        renewed.Should().BeAfter(initial);

        await using var configuredHandle = handle!.ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms the handle signals lease loss when a renewal attempt throws.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task LeaseHandle_WhenRenewalFails_ShouldCancelLeaseLost()
    {
        var databaseName = "litebus-ef-edge-lease-failed-" + Guid.NewGuid().ToString("N");
        var options = CreateInMemoryOptions();
        options.LeaseDuration = TimeSpan.FromSeconds(30);
        options.RenewInterval = TimeSpan.FromMilliseconds(100);
        var setup = CreateInMemoryContext(databaseName, options);
        await using (setup.ConfigureAwait(false))
        {
            await setup.Database.EnsureCreatedAsync().ConfigureAwait(false);
        }

        var calls = 0;
        Task<IntegrationRecurringDbContext> Factory(CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref calls) == 2)
            {
                throw new InvalidOperationException("edge-renewal-boom");
            }

            return Task.FromResult(CreateInMemoryContext(databaseName, options));
        }

        var lease = new EfCoreRecurringCommandLease<IntegrationRecurringDbContext>(Factory, options);
        var leaseName = "edge-lease-failed-" + Guid.NewGuid().ToString("N");
        var handle = await lease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
        handle.Should().NotBeNull();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!handle!.LeaseLost.IsCancellationRequested)
        {
            await Task.Delay(50, timeout.Token).ConfigureAwait(false);
        }

        handle!.LeaseLost.IsCancellationRequested.Should().BeTrue();

        await using var configuredHandle = handle!.ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms the lease acquisition honors a cancelled token.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task TryAcquireAsync_WithCancelledToken_ShouldThrowOperationCanceledException()
    {
        var lease = CreateInMemoryLease(
            CreateInMemoryOptions(),
            "litebus-ef-edge-lease-cancel-" + Guid.NewGuid().ToString("N"));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        var act = () => lease.TryAcquireAsync("edge-cancelled", cancelled.Token);

        await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms the occurrence store rejects a missing Entity Framework context factory.
    /// </summary>
    [Fact]
    public void OccurrenceStore_WithNullDbContextFactory_ShouldThrowArgumentNullException()
    {
        Action act = () => _ = new EfCoreRecurringOccurrenceStore<IntegrationRecurringDbContext>(
            (IDbContextFactory<IntegrationRecurringDbContext>) null!);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Confirms the occurrence store rejects a missing context factory delegate.
    /// </summary>
    [Fact]
    public void OccurrenceStore_WithNullContextFunc_ShouldThrowArgumentNullException()
    {
        Action act = () => _ = new EfCoreRecurringOccurrenceStore<IntegrationRecurringDbContext>(
            (Func<CancellationToken, Task<IntegrationRecurringDbContext>>) null!);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Confirms the occurrence store validates its options on construction.
    /// </summary>
    [Fact]
    public void OccurrenceStore_WithInvalidOptions_ShouldThrowArgumentException()
    {
        var databaseName = "litebus-ef-edge-store-options-" + Guid.NewGuid().ToString("N");
        var options = new EntityFrameworkCoreRecurringLeaseOptions
        {
            OccurrenceTableName = "   "
        };

        Action act = () => _ = new EfCoreRecurringOccurrenceStore<IntegrationRecurringDbContext>(
            token => Task.FromResult(CreateInMemoryContext(databaseName, CreateInMemoryOptions())),
            options);

        act.Should().Throw<ArgumentException>();
    }

    /// <summary>
    ///     Confirms the occurrence write rejects a missing occurrence.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task TryRecordAsync_WithNullOccurrence_ShouldThrowArgumentNullException()
    {
        var store = CreateInMemoryStore("litebus-ef-edge-store-null-" + Guid.NewGuid().ToString("N"));

        var act = () => store.TryRecordAsync(null!, CancellationToken.None).AsTask();

        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms the occurrence write rejects a missing loop name.
    /// </summary>
    /// <param name="loopName">The invalid loop name.</param>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task TryRecordAsync_WithMissingLoopName_ShouldThrowArgumentException(string? loopName)
    {
        var store = CreateInMemoryStore("litebus-ef-edge-store-loop-" + Guid.NewGuid().ToString("N"));
        var occurrence = new RecurringOccurrence(
            loopName!,
            "edge-tenant",
            "edge-key",
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

        var act = () => store.TryRecordAsync(occurrence, CancellationToken.None).AsTask();

        await act.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms the occurrence write rejects a missing occurrence key.
    /// </summary>
    /// <param name="occurrenceKey">The invalid occurrence key.</param>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task TryRecordAsync_WithMissingOccurrenceKey_ShouldThrowArgumentException(string? occurrenceKey)
    {
        var store = CreateInMemoryStore("litebus-ef-edge-store-key-" + Guid.NewGuid().ToString("N"));
        var occurrence = new RecurringOccurrence(
            "edge-loop",
            "edge-tenant",
            occurrenceKey!,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

        var act = () => store.TryRecordAsync(occurrence, CancellationToken.None).AsTask();

        await act.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms the occurrence read rejects a missing loop name.
    /// </summary>
    /// <param name="loopName">The invalid loop name.</param>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetLastAsync_WithMissingLoopName_ShouldThrowArgumentException(string? loopName)
    {
        var store = CreateInMemoryStore("litebus-ef-edge-store-read-" + Guid.NewGuid().ToString("N"));

        var act = () => store.GetLastAsync(loopName!, null, CancellationToken.None).AsTask();

        await act.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms the occurrence read returns null when nothing was recorded.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task GetLastAsync_WithNoRecordedOccurrences_ShouldReturnNull()
    {
        var store = CreateInMemoryStore("litebus-ef-edge-store-empty-" + Guid.NewGuid().ToString("N"));

        (await store.GetLastAsync("missing-loop", null, CancellationToken.None).ConfigureAwait(false)).Should().BeNull();
    }

    /// <summary>
    ///     Confirms the in-memory occurrence store records once, rejects the duplicate key, and reads the row back.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task TryRecordAsync_WithInMemoryProvider_ShouldRecordRejectDuplicateAndReadLast()
    {
        var store = CreateInMemoryStore("litebus-ef-edge-store-roundtrip-" + Guid.NewGuid().ToString("N"));
        var scheduledAt = DateTimeOffset.UtcNow;
        var occurrence = new RecurringOccurrence(
            "edge-loop",
            "edge-tenant",
            "edge-key-" + Guid.NewGuid().ToString("N"),
            scheduledAt,
            scheduledAt.AddMinutes(1));

        (await store.TryRecordAsync(occurrence, CancellationToken.None).ConfigureAwait(false)).Should().BeTrue();
        (await store.TryRecordAsync(occurrence, CancellationToken.None).ConfigureAwait(false)).Should().BeFalse();
        (await store.GetLastAsync("edge-loop", "edge-tenant", CancellationToken.None).ConfigureAwait(false))
            .Should().Be(occurrence);
    }

    /// <summary>
    ///     Confirms the occurrence read returns the latest scheduled instant and then the latest recorded instant.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task GetLastAsync_WithSeveralOccurrences_ShouldReturnLatestScheduledThenRecorded()
    {
        var store = CreateInMemoryStore("litebus-ef-edge-store-order-" + Guid.NewGuid().ToString("N"));
        var baseTime = DateTimeOffset.UtcNow;
        var first = new RecurringOccurrence("edge-order", "edge-tenant", "edge-k1", baseTime.AddHours(-2), baseTime.AddHours(-2));
        var second = new RecurringOccurrence("edge-order", "edge-tenant", "edge-k2", baseTime.AddHours(-1), baseTime.AddHours(-1));
        var third = new RecurringOccurrence("edge-order", "edge-tenant", "edge-k3", baseTime.AddHours(-1), baseTime);

        (await store.TryRecordAsync(first, CancellationToken.None).ConfigureAwait(false)).Should().BeTrue();
        (await store.TryRecordAsync(second, CancellationToken.None).ConfigureAwait(false)).Should().BeTrue();
        (await store.TryRecordAsync(third, CancellationToken.None).ConfigureAwait(false)).Should().BeTrue();

        (await store.GetLastAsync("edge-order", "edge-tenant", CancellationToken.None).ConfigureAwait(false))
            .Should().Be(third);
    }

    /// <summary>
    ///     Confirms the occurrence read isolates loops and tenants from each other.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task GetLastAsync_WithTenants_ShouldIsolateByTenant()
    {
        var store = CreateInMemoryStore("litebus-ef-edge-store-tenants-" + Guid.NewGuid().ToString("N"));
        var at = DateTimeOffset.UtcNow;
        var tenantA = new RecurringOccurrence("edge-tenant-loop", "tenant-a", "edge-ta", at, at);
        var tenantB = new RecurringOccurrence("edge-tenant-loop", "tenant-b", "edge-tb", at.AddMinutes(1), at.AddMinutes(1));
        var unscoped = new RecurringOccurrence("edge-tenant-loop", null, "edge-tn", at.AddMinutes(2), at.AddMinutes(2));

        (await store.TryRecordAsync(tenantA, CancellationToken.None).ConfigureAwait(false)).Should().BeTrue();
        (await store.TryRecordAsync(tenantB, CancellationToken.None).ConfigureAwait(false)).Should().BeTrue();
        (await store.TryRecordAsync(unscoped, CancellationToken.None).ConfigureAwait(false)).Should().BeTrue();

        (await store.GetLastAsync("edge-tenant-loop", "tenant-a", CancellationToken.None).ConfigureAwait(false))
            .Should().Be(tenantA);
        (await store.GetLastAsync("edge-tenant-loop", "tenant-b", CancellationToken.None).ConfigureAwait(false))
            .Should().Be(tenantB);
        (await store.GetLastAsync("edge-tenant-loop", null, CancellationToken.None).ConfigureAwait(false))
            .Should().Be(unscoped);
        (await store.GetLastAsync("edge-tenant-loop", "unknown", CancellationToken.None).ConfigureAwait(false))
            .Should().BeNull();
        (await store.GetLastAsync("other-loop", "tenant-a", CancellationToken.None).ConfigureAwait(false))
            .Should().BeNull();
    }

    /// <summary>
    ///     Confirms the occurrence write honors a cancelled token.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task TryRecordAsync_WithCancelledToken_ShouldThrowOperationCanceledException()
    {
        var store = CreateInMemoryStore("litebus-ef-edge-store-cancel-" + Guid.NewGuid().ToString("N"));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var occurrence = new RecurringOccurrence(
            "edge-loop",
            null,
            "edge-key",
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

        var act = () => store.TryRecordAsync(occurrence, cancelled.Token).AsTask();

        await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms the occurrence read honors a cancelled token.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task GetLastAsync_WithCancelledToken_ShouldThrowOperationCanceledException()
    {
        var store = CreateInMemoryStore("litebus-ef-edge-store-read-cancel-" + Guid.NewGuid().ToString("N"));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        var act = () => store.GetLastAsync("edge-loop", null, cancelled.Token).AsTask();

        await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms a SQLite lease grants one holder, blocks a second holder, and is released on disposal.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task TryAcquireAsync_WithSqliteProvider_ShouldGrantBlockAndRegrant()
    {
        var options = RecurringSqliteWalFixture.StoreOptions();
        var first = new EfCoreRecurringCommandLease<IntegrationRecurringDbContext>(
            token => Task.FromResult(_fixture.CreateContext(options)),
            options);
        var second = new EfCoreRecurringCommandLease<IntegrationRecurringDbContext>(
            token => Task.FromResult(_fixture.CreateContext(options)),
            options);
        var leaseName = "edge-sqlite-" + Guid.NewGuid().ToString("N");

        var handle = await first.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
        handle.Should().NotBeNull();

        await using (handle!.ConfigureAwait(false))
        {
            (await second.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false)).Should().BeNull();
        }

        var reacquired = await second.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
        reacquired.Should().NotBeNull();
        await using var configuredReacquired = reacquired!.ConfigureAwait(false);
    }

    /// <summary>
    ///     Confirms a second holder takes over a SQLite lease row whose expiration has passed.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task TryAcquireAsync_WithExpiredSqliteLease_ShouldTakeOver()
    {
        var options = RecurringSqliteWalFixture.StoreOptions();
        var first = new EfCoreRecurringCommandLease<IntegrationRecurringDbContext>(
            token => Task.FromResult(_fixture.CreateContext(options)),
            options);
        var second = new EfCoreRecurringCommandLease<IntegrationRecurringDbContext>(
            token => Task.FromResult(_fixture.CreateContext(options)),
            options);
        var leaseName = "edge-sqlite-expiry-" + Guid.NewGuid().ToString("N");

        var handle = await first.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
        handle.Should().NotBeNull();

        await using (handle!.ConfigureAwait(false))
        {
            (await second.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false)).Should().BeNull();

            var expireContext = _fixture.CreateContext();
            await using (expireContext.ConfigureAwait(false))
            {
                await expireContext.RecurringLeases
                    .Where(lease => lease.LeaseName == leaseName)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(lease => lease.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-5))
                            .SetProperty(lease => lease.RenewedAt, DateTimeOffset.UtcNow.AddMinutes(-5)),
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }

            var takenOver = await second.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
            takenOver.Should().NotBeNull();
            await using var configuredTakenOver = takenOver!.ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Confirms the SQLite lease acquisition reuses an ambient transaction instead of starting its own.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task TryAcquireAsync_WithAmbientTransaction_ShouldAcquireWithoutStartingOwnTransaction()
    {
        var options = RecurringSqliteWalFixture.StoreOptions();
        var setup = _fixture.CreateContext(options);
        await using (setup.ConfigureAwait(false))
        {
            await setup.Database.EnsureCreatedAsync().ConfigureAwait(false);
        }

        var ambient = _fixture.CreateContext(options);
        await using (ambient.ConfigureAwait(false))
        {
            var transaction = await ambient.Database
                .BeginTransactionAsync(CancellationToken.None)
                .ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                var calls = 0;
                Task<IntegrationRecurringDbContext> Factory(CancellationToken cancellationToken)
                {
                    return Task.FromResult(Interlocked.Increment(ref calls) == 1
                        ? ambient
                        : _fixture.CreateContext(options));
                }

                var lease = new EfCoreRecurringCommandLease<IntegrationRecurringDbContext>(Factory, options);
                var leaseName = "edge-ambient-" + Guid.NewGuid().ToString("N");

                var handle = await lease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                handle.Should().NotBeNull();
                await using var configuredHandle = handle!.ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Confirms the SQLite occurrence store inserts once, ignores the duplicate key, and reads the row back.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task TryRecordAsync_WithSqliteProvider_ShouldInsertAndIgnoreDuplicate()
    {
        await _fixture.ResetOccurrencesAsync().ConfigureAwait(false);

        var options = RecurringSqliteWalFixture.StoreOptions();
        var store = new EfCoreRecurringOccurrenceStore<IntegrationRecurringDbContext>(
            token => Task.FromResult(_fixture.CreateContext(options)),
            options);
        var at = DateTimeOffset.UtcNow;
        var occurrence = new RecurringOccurrence(
            "edge-sqlite-loop",
            "edge-tenant",
            "edge-sqlite-" + Guid.NewGuid().ToString("N"),
            at,
            at);

        (await store.TryRecordAsync(occurrence, CancellationToken.None).ConfigureAwait(false)).Should().BeTrue();
        (await store.TryRecordAsync(occurrence, CancellationToken.None).ConfigureAwait(false)).Should().BeFalse();
        (await store.GetLastAsync("edge-sqlite-loop", "edge-tenant", CancellationToken.None).ConfigureAwait(false))
            .Should().Be(occurrence);
    }

    /// <summary>
    ///     Builds the recurring lease module against a capturing module configuration.
    /// </summary>
    /// <param name="options">The lease and occurrence store options.</param>
    /// <returns>The module configuration holding the registrations.</returns>
    private static FakeModuleConfiguration BuildModuleWithOptions(EntityFrameworkCoreRecurringLeaseOptions options)
    {
        var module = new EfCoreRecurringLeaseModule<IntegrationRecurringDbContext>(options);
        var configuration = new FakeModuleConfiguration();
        module.Build(configuration);

        return configuration;
    }

    /// <summary>
    ///     Creates the options used by the in-memory edge tests.
    /// </summary>
    /// <returns>The recurring lease options.</returns>
    private static EntityFrameworkCoreRecurringLeaseOptions CreateInMemoryOptions()
    {
        return new EntityFrameworkCoreRecurringLeaseOptions
        {
            TableName = "recurring_leases_ef_edge_tests",
            OccurrenceTableName = "recurring_occurrences_ef_edge_tests",
            Provider = EfCoreStorageProvider.InMemory
        };
    }

    /// <summary>
    ///     Creates SQLite options with custom table names that isolate one model mapping test.
    /// </summary>
    /// <param name="tableName">The lease table name.</param>
    /// <param name="occurrenceTableName">The occurrence table name.</param>
    /// <param name="schemaName">The optional schema name.</param>
    /// <returns>The configured options.</returns>
    private static EntityFrameworkCoreRecurringLeaseOptions CreateSqliteOptions(
        string tableName,
        string occurrenceTableName,
        string? schemaName = null)
    {
        return new EntityFrameworkCoreRecurringLeaseOptions
        {
            TableName = tableName,
            OccurrenceTableName = occurrenceTableName,
            SchemaName = schemaName,
            LeaseDuration = TimeSpan.FromMinutes(5),
            RenewInterval = TimeSpan.FromSeconds(10),
            Provider = EfCoreStorageProvider.Sqlite
        };
    }

    /// <summary>
    ///     Creates an in-memory context with an isolated model cache key.
    /// </summary>
    /// <param name="databaseName">The in-memory database name.</param>
    /// <param name="options">The recurring lease options that describe the model.</param>
    /// <returns>The configured context.</returns>
    private static IntegrationRecurringDbContext CreateInMemoryContext(
        string databaseName,
        EntityFrameworkCoreRecurringLeaseOptions options)
    {
        var builder = new DbContextOptionsBuilder<IntegrationRecurringDbContext>()
            .UseInMemoryDatabase(databaseName)
            .ReplaceService<IModelCacheKeyFactory, IntegrationRecurringDbContext.ModelCacheKeyFactory>();

        return new IntegrationRecurringDbContext(builder.Options, options, EfCoreStorageProvider.InMemory);
    }

    /// <summary>
    ///     Creates an in-memory lease with an isolated database.
    /// </summary>
    /// <param name="options">The lease options.</param>
    /// <param name="databaseName">The isolated in-memory database name.</param>
    /// <returns>The lease under test.</returns>
    private static EfCoreRecurringCommandLease<IntegrationRecurringDbContext> CreateInMemoryLease(
        EntityFrameworkCoreRecurringLeaseOptions options,
        string databaseName)
    {
        return new EfCoreRecurringCommandLease<IntegrationRecurringDbContext>(
            token => Task.FromResult(CreateInMemoryContext(databaseName, options)),
            options);
    }

    /// <summary>
    ///     Creates an in-memory occurrence store with an isolated database.
    /// </summary>
    /// <param name="databaseName">The isolated in-memory database name.</param>
    /// <returns>The store under test.</returns>
    private static EfCoreRecurringOccurrenceStore<IntegrationRecurringDbContext> CreateInMemoryStore(string databaseName)
    {
        var options = CreateInMemoryOptions();

        return new EfCoreRecurringOccurrenceStore<IntegrationRecurringDbContext>(
            token => Task.FromResult(CreateInMemoryContext(databaseName, options)),
            options);
    }

    /// <summary>
    ///     Reads the renewal timestamp of one in-memory lease row.
    /// </summary>
    /// <param name="databaseName">The in-memory database name.</param>
    /// <param name="options">The recurring lease options that describe the model.</param>
    /// <param name="leaseName">The lease name.</param>
    /// <returns>The current renewal timestamp.</returns>
    private static async Task<DateTimeOffset> ReadLeaseRenewedAtAsync(
        string databaseName,
        EntityFrameworkCoreRecurringLeaseOptions options,
        string leaseName)
    {
        var context = CreateInMemoryContext(databaseName, options);
        await using (context.ConfigureAwait(false))
        {
            return await context.RecurringLeases
                .AsNoTracking()
                .Where(lease => lease.LeaseName == leaseName)
                .Select(lease => lease.RenewedAt)
                .SingleAsync(CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    private sealed class FakeDependencyRegistry : IDependencyRegistry
    {
        private readonly List<DependencyDescriptor> _descriptors = [];

        public int Count => _descriptors.Count;

        public void Register(DependencyDescriptor descriptor)
        {
            ArgumentNullException.ThrowIfNull(descriptor);

            _descriptors.Add(descriptor);
        }

        public void RegisterCollection(DependencyDescriptor descriptor)
        {
            ArgumentNullException.ThrowIfNull(descriptor);

            _descriptors.Add(descriptor);
        }

        public IEnumerator<DependencyDescriptor> GetEnumerator()
        {
            return _descriptors.GetEnumerator();
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

    private sealed class FakeModuleConfiguration : IModuleConfiguration
    {
        private readonly List<Type> _startupTasks = [];
        private readonly List<Type> _backgroundServices = [];
        private readonly List<DiagnosticCheckDescriptor> _diagnosticChecks = [];
        private readonly List<Action> _compositionValidations = [];
        private readonly Dictionary<Type, object> _contexts = [];

        public IDependencyRegistry DependencyRegistry { get; } = new FakeDependencyRegistry();

        public IReadOnlyList<Type> StartupTasks => _startupTasks;

        public IReadOnlyList<Type> BackgroundServices => _backgroundServices;

        public IReadOnlyList<DiagnosticCheckDescriptor> DiagnosticChecks => _diagnosticChecks;

        public IReadOnlyList<Action> CompositionValidations => _compositionValidations;

        public void RegisterStartupTask(Type implementationType)
        {
            _startupTasks.Add(implementationType);
        }

        public void RegisterBackgroundService(Type implementationType)
        {
            _backgroundServices.Add(implementationType);
        }

        public void RegisterDiagnosticCheck(Type implementationType, string name)
        {
            _diagnosticChecks.Add(new DiagnosticCheckDescriptor(implementationType, name));
        }

        public void RegisterCompositionValidation(Action validate)
        {
            _compositionValidations.Add(validate);
        }

        public T GetContext<T>()
            where T : class
        {
            if (_contexts.TryGetValue(typeof(T), out var context))
            {
                return (T) context;
            }

            throw new LiteBusConfigurationException($"Context of type '{typeof(T).Name}' was not found.");
        }

        public void SetContext<T>(T context)
            where T : class
        {
            _contexts[typeof(T)] = context;
        }

        public bool TryGetContext<T>(out T? context)
            where T : class
        {
            if (_contexts.TryGetValue(typeof(T), out var stored))
            {
                context = (T) stored;

                return true;
            }

            context = null;

            return false;
        }

        public T GetOrCreateContext<T>(Func<T> factory)
            where T : class
        {
            if (TryGetContext(out T? existing) && existing is not null)
            {
                return existing;
            }

            var created = factory();
            SetContext(created);

            return created;
        }
    }

    private sealed class FakeServiceProvider : IServiceProvider
    {
        private readonly Dictionary<Type, object?> _services = [];

        public void Add(Type serviceType, object service)
        {
            _services[serviceType] = service;
        }

        public object? GetService(Type serviceType)
        {
            return _services.TryGetValue(serviceType, out var service) ? service : null;
        }
    }

    private sealed class FakeRecurringDbContextFactory : IDbContextFactory<IntegrationRecurringDbContext>
    {
        private readonly Func<IntegrationRecurringDbContext> _create;

        public FakeRecurringDbContextFactory(Func<IntegrationRecurringDbContext> create)
        {
            _create = create;
        }

        public IntegrationRecurringDbContext CreateDbContext()
        {
            return _create();
        }

        public Task<IntegrationRecurringDbContext> CreateDbContextAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(_create());
        }
    }
}
