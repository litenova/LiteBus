using System.Reflection;
using LiteBus.Inbox.Abstractions;
using LiteBus.Inbox.Storage.PostgreSql;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LiteBus.Storage.UnitTests.PostgreSql.Inbox;

/// <summary>
///     Verifies PostgreSQL inbox store clock selection and module time provider resolution without a database.
/// </summary>
public sealed class PostgreSqlInboxStoreTimeProviderTests
{
    /// <summary>
    ///     Confirms a store built without a time provider keeps the database clock.
    /// </summary>
    [Fact]
    public void ConstructorWithoutTimeProvider_UsesSystemClock()
    {
        using var dataSource = CreateDataSource();
        var store = new PostgreSqlInboxStore(dataSource, new PostgreSqlInboxStoreOptions());

        GetField<bool>(store, "_useExplicitClock").Should().BeFalse();
        GetField<TimeProvider>(store, "_timeProvider").Should().BeSameAs(TimeProvider.System);
    }

    /// <summary>
    ///     Confirms a store built with <see cref="TimeProvider.System" /> keeps the database clock.
    /// </summary>
    [Fact]
    public void ConstructorWithSystemTimeProvider_KeepsDatabaseClock()
    {
        using var dataSource = CreateDataSource();
        var store = new PostgreSqlInboxStore(dataSource, new PostgreSqlInboxStoreOptions(), TimeProvider.System);

        GetField<bool>(store, "_useExplicitClock").Should().BeFalse();
        GetField<TimeProvider>(store, "_timeProvider").Should().BeSameAs(TimeProvider.System);
    }

    /// <summary>
    ///     Confirms a store built with a non-system time provider records the explicit clock.
    /// </summary>
    [Fact]
    public void ConstructorWithExplicitTimeProvider_UsesExplicitClock()
    {
        using var dataSource = CreateDataSource();
        var clock = new FixedTimeProvider(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero));

        var store = new PostgreSqlInboxStore(dataSource, new PostgreSqlInboxStoreOptions(), clock);

        GetField<bool>(store, "_useExplicitClock").Should().BeTrue();
        GetField<TimeProvider>(store, "_timeProvider").Should().BeSameAs(clock);
    }

    /// <summary>
    ///     Confirms the module resolves the registered time provider and shares one store across role interfaces.
    /// </summary>
    [Fact]
    public void Module_ResolvesTimeProviderFromServices()
    {
        var clock = new FixedTimeProvider(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();

        services.AddSingleton<TimeProvider>(clock);
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });
            registry.AddInbox(inbox => inbox.UsePostgreSqlStorage(postgres =>
            {
                postgres.UseConnectionString("Host=127.0.0.1;Port=1;Database=x;Username=u;Password=p;Timeout=1");
                postgres.DisableSchemaInitialization();
            }));
        });

        using var provider = services.BuildServiceProvider();

        var store = provider.GetRequiredService<IInboxStore>();

        store.Should().BeOfType<PostgreSqlInboxStore>();
        GetField<bool>(store, "_useExplicitClock").Should().BeTrue();
        GetField<TimeProvider>(store, "_timeProvider").Should().BeSameAs(clock);
        provider.GetRequiredService<IInboxLeaseStore>().Should().BeSameAs(store);

        var registration = provider.GetRequiredService<PostgreSqlInboxStoreRegistration>();
        GetField<TimeProvider>(registration, "_timeProvider").Should().BeSameAs(clock);
    }

    /// <summary>
    ///     Creates a data source that is never connected.
    /// </summary>
    /// <returns>The unopened data source.</returns>
    private static NpgsqlDataSource CreateDataSource()
    {
        return NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Database=x;Username=u;Password=p;Timeout=1");
    }

    /// <summary>
    ///     Reads a private field value from a store or registration instance.
    /// </summary>
    /// <typeparam name="T">The field type.</typeparam>
    /// <param name="target">The instance carrying the field.</param>
    /// <param name="fieldName">The field name.</param>
    /// <returns>The field value.</returns>
    private static T GetField<T>(object target, string fieldName)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);

        field.Should().NotBeNull();
        return (T) field!.GetValue(target)!;
    }

    /// <summary>
    ///     A <see cref="TimeProvider" /> that reports one fixed instant.
    /// </summary>
    private sealed class FixedTimeProvider : TimeProvider
    {
        /// <summary>
        ///     The instant reported by <see cref="GetUtcNow" />.
        /// </summary>
        private readonly DateTimeOffset _now;

        /// <summary>
        ///     Initializes a new instance of the <see cref="FixedTimeProvider" /> class.
        /// </summary>
        /// <param name="now">The instant to report.</param>
        public FixedTimeProvider(DateTimeOffset now)
        {
            _now = now;
        }

        /// <summary>
        ///     Gets the fixed instant.
        /// </summary>
        /// <returns>The fixed instant.</returns>
        public override DateTimeOffset GetUtcNow()
        {
            return _now;
        }
    }
}
