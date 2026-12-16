using System;
using System.Reflection;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Storage.PostgreSql;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LiteBus.Storage.UnitTests.PostgreSql.Outbox;

/// <summary>
///     Verifies the PostgreSQL outbox store applies an explicit <see cref="TimeProvider" /> only when one other
///     than <see cref="TimeProvider.System" /> is supplied, so lease statements keep the database clock otherwise.
/// </summary>
public sealed class PostgreSqlOutboxStoreTimeProviderTests
{
    /// <summary>
    ///     Confirms a non-system clock makes the store read lease timestamps from that clock.
    /// </summary>
    [Fact]
    public void Constructor_WithExplicitTimeProvider_ShouldUseExplicitClock()
    {
        using var dataSource = CreateDataSource();
        var clock = new FixedTimeProvider(DateTimeOffset.UtcNow.AddDays(1));

        var store = new PostgreSqlOutboxStore(dataSource, null, clock);

        GetField<bool>(store, "_useExplicitClock").Should().BeTrue();
        GetField<TimeProvider>(store, "_timeProvider").Should().BeSameAs(clock);
    }

    /// <summary>
    ///     Confirms the system clock keeps lease statements on the database clock.
    /// </summary>
    [Fact]
    public void Constructor_WithSystemTimeProvider_ShouldNotUseExplicitClock()
    {
        using var dataSource = CreateDataSource();

        var store = new PostgreSqlOutboxStore(dataSource, null, TimeProvider.System);

        GetField<bool>(store, "_useExplicitClock").Should().BeFalse();
        GetField<TimeProvider>(store, "_timeProvider").Should().BeSameAs(TimeProvider.System);
    }

    /// <summary>
    ///     Confirms omitting the clock defaults to the system clock without the explicit flag.
    /// </summary>
    [Fact]
    public void Constructor_WithoutTimeProvider_ShouldDefaultToSystemClock()
    {
        using var dataSource = CreateDataSource();

        var store = new PostgreSqlOutboxStore(dataSource);

        GetField<bool>(store, "_useExplicitClock").Should().BeFalse();
        GetField<TimeProvider>(store, "_timeProvider").Should().BeSameAs(TimeProvider.System);
    }

    /// <summary>
    ///     Confirms the registration carries the supplied clock into bound stores.
    /// </summary>
    [Fact]
    public void Registration_WithExplicitTimeProvider_ShouldCarryClock()
    {
        using var dataSource = CreateDataSource();
        var clock = new FixedTimeProvider(DateTimeOffset.UtcNow.AddDays(1));

        var registration = new PostgreSqlOutboxStoreRegistration(dataSource, new PostgreSqlOutboxStoreOptions(), clock);

        GetField<TimeProvider>(registration, "_timeProvider").Should().BeSameAs(clock);
    }

    /// <summary>
    ///     Confirms the module resolves the registered clock from dependency injection and shares one store
    ///     instance across the store role interfaces.
    /// </summary>
    [Fact]
    public void Module_WithRegisteredTimeProvider_ShouldResolveStoreWithExplicitClock()
    {
        using var dataSource = CreateDataSource();
        var clock = new FixedTimeProvider(DateTimeOffset.UtcNow.AddDays(1));
        var services = new ServiceCollection();

        services.AddSingleton<TimeProvider>(clock);
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });

            registry.AddOutbox(outbox => outbox.UsePostgreSqlStorage(postgres =>
            {
                postgres.UseDataSource(dataSource);
                postgres.DisableSchemaInitialization();
            }));
        });

        using var provider = services.BuildServiceProvider();

        var store = provider.GetRequiredService<IOutboxStore>();
        var leaseStore = provider.GetRequiredService<IOutboxLeaseStore>();
        var registration = provider.GetRequiredService<PostgreSqlOutboxStoreRegistration>();

        leaseStore.Should().BeSameAs(store);
        GetField<bool>(store, "_useExplicitClock").Should().BeTrue();
        GetField<TimeProvider>(store, "_timeProvider").Should().BeSameAs(clock);
        GetField<TimeProvider>(registration, "_timeProvider").Should().BeSameAs(clock);
    }

    /// <summary>
    ///     Confirms the module leaves the store on the database clock when no clock is registered.
    /// </summary>
    [Fact]
    public void Module_WithoutRegisteredTimeProvider_ShouldKeepDatabaseClock()
    {
        using var dataSource = CreateDataSource();
        var services = new ServiceCollection();

        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });

            registry.AddOutbox(outbox => outbox.UsePostgreSqlStorage(postgres =>
            {
                postgres.UseDataSource(dataSource);
                postgres.DisableSchemaInitialization();
            }));
        });

        using var provider = services.BuildServiceProvider();

        var store = provider.GetRequiredService<IOutboxStore>();

        GetField<bool>(store, "_useExplicitClock").Should().BeFalse();
        GetField<TimeProvider>(store, "_timeProvider").Should().BeSameAs(TimeProvider.System);
    }

    /// <summary>
    ///     Creates a data source for a host that refuses connections, because these tests never open one.
    /// </summary>
    /// <returns>The unopened data source.</returns>
    private static NpgsqlDataSource CreateDataSource()
    {
        return NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Database=x;Username=u;Password=p;Timeout=1");
    }

    /// <summary>
    ///     Reads a private instance field by name.
    /// </summary>
    /// <typeparam name="T">The field type.</typeparam>
    /// <param name="target">The object carrying the field.</param>
    /// <param name="fieldName">The private field name.</param>
    /// <returns>The field value.</returns>
    private static T GetField<T>(object target, string fieldName)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance);
        field.Should().NotBeNull($"the field '{fieldName}' must exist on {target.GetType().Name}");

        return (T) field!.GetValue(target)!;
    }

    /// <summary>
    ///     A <see cref="TimeProvider" /> that always reports one fixed instant.
    /// </summary>
    private sealed class FixedTimeProvider : TimeProvider
    {
        /// <summary>
        ///     The instant the clock reports.
        /// </summary>
        private DateTimeOffset _utcNow;

        /// <summary>
        ///     Initializes a new instance of the <see cref="FixedTimeProvider" /> class.
        /// </summary>
        /// <param name="utcNow">The instant the clock reports.</param>
        public FixedTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow()
        {
            return _utcNow;
        }

    }
}
