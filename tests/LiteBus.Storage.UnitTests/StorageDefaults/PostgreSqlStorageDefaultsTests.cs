using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Storage.PostgreSql;
using LiteBus.Outbox.Storage.PostgreSql.Exceptions;
using LiteBus.Runtime.Abstractions.Hosting;
using LiteBus.Storage.PostgreSql;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LiteBus.Storage.UnitTests.StorageDefaults;

public sealed class PostgreSqlStorageDefaultsTests
{
    private const string SharedConnectionString =
        "Host=localhost;Database=orders;Username=app;Password=secret";

    private const string BridgeConnectionString =
        "Host=localhost;Database=billing;Username=app;Password=secret";

    [Fact]
    public void OutboxBridge_WithNoSettings_UsesSharedDefaults()
    {
        using var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.UsePostgreSqlDefaults(SharedConnectionString);
                registry.AddMessaging(_ => { });
                registry.AddOutbox(outbox => outbox.UsePostgreSqlStorage(_ => { }));
            })
            .BuildServiceProvider();

        var shared = provider.GetRequiredService<PostgreSqlStorageDefaults>();
        var registration = provider.GetRequiredService<PostgreSqlOutboxStoreRegistration>();

        registration.DataSource.Should().BeSameAs(shared.DataSource);
        provider.GetRequiredService<IOutboxStore>().Should().NotBeNull();
    }

    [Fact]
    public void OutboxBridge_WithOwnDataSource_KeepsIt()
    {
        using var sharedDataSource = NpgsqlDataSource.Create(SharedConnectionString);
        using var bridgeDataSource = NpgsqlDataSource.Create(BridgeConnectionString);

        using var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.UsePostgreSqlDefaults(sharedDataSource);
                registry.AddMessaging(_ => { });
                registry.AddOutbox(outbox => outbox.UsePostgreSqlStorage(postgres =>
                    postgres.UseDataSource(bridgeDataSource)));
            })
            .BuildServiceProvider();

        var shared = provider.GetRequiredService<PostgreSqlStorageDefaults>();
        var registration = provider.GetRequiredService<PostgreSqlOutboxStoreRegistration>();

        shared.DataSource.Should().BeSameAs(sharedDataSource);
        registration.DataSource.Should().BeSameAs(bridgeDataSource);
    }

    [Fact]
    public void OutboxBridge_WithNoSettingsAndNoDefaults_Throws()
    {
        var act = () => new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddOutbox(outbox => outbox.UsePostgreSqlStorage(_ => { }));
            })
            .BuildServiceProvider();

        act.Should().Throw<OutboxPostgreSqlStorageConfigurationException>()
            .WithMessage("*UsePostgreSqlDefaults*");
    }

    [Fact]
    public void OutboxBridge_WithDefaultsRegisteredAfterBridge_StillUsesSharedDefaults()
    {
        using var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddOutbox(outbox => outbox.UsePostgreSqlStorage(_ => { }));
                registry.UsePostgreSqlDefaults(SharedConnectionString);
            })
            .BuildServiceProvider();

        var shared = provider.GetRequiredService<PostgreSqlStorageDefaults>();
        var registration = provider.GetRequiredService<PostgreSqlOutboxStoreRegistration>();

        registration.DataSource.Should().BeSameAs(shared.DataSource);
    }

    [Fact]
    public void SharedDefaults_WithSchemaDisabled_SkipsBridgeInitializer()
    {
        using var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.UsePostgreSqlDefaults(
                    SharedConnectionString,
                    defaults => defaults.DisableSchemaInitialization());
                registry.AddMessaging(_ => { });
                registry.AddOutbox(outbox => outbox.UsePostgreSqlStorage(_ => { }));
            })
            .BuildServiceProvider();

        var manifest = provider.GetRequiredService<LiteBusHostManifest>();

        manifest.StartupTasks.Should().NotContain(typeof(PostgreSqlOutboxSchemaInitializer));
    }

    [Fact]
    public void SharedDefaults_WithSchemaEnabled_RegistersBridgeInitializer()
    {
        using var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.UsePostgreSqlDefaults(SharedConnectionString);
                registry.AddMessaging(_ => { });
                registry.AddOutbox(outbox => outbox.UsePostgreSqlStorage(_ => { }));
            })
            .BuildServiceProvider();

        var manifest = provider.GetRequiredService<LiteBusHostManifest>();

        manifest.StartupTasks.Should().Contain(typeof(PostgreSqlOutboxSchemaInitializer));
    }

    [Fact]
    public void OutboxBridge_WithSharedImmediateCommit_AllowsResolveWithoutTransaction()
    {
        using var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.UsePostgreSqlDefaults(
                    SharedConnectionString,
                    defaults => defaults.UseAmbientTransactionMode(TransactionalWriteMode.AllowImmediateCommit));
                registry.AddMessaging(_ => { });
                registry.AddOutbox(outbox => outbox.UsePostgreSqlStorage(postgres =>
                {
                    postgres.DisableSchemaInitialization();
                    postgres.EnableAmbientTransactionProvider();
                }));
            })
            .BuildServiceProvider();

        using var scope = provider.CreateScope();
        var participant = scope.ServiceProvider.GetRequiredService<PostgreSqlTransactionalOutboxParticipant>();

        var act = () => participant.ResolveStore();

        act.Should().NotThrow();
    }

    [Fact]
    public void OutboxBridge_WithExplicitRequireMode_KeepsItDespiteSharedImmediateCommit()
    {
        using var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.UsePostgreSqlDefaults(
                    SharedConnectionString,
                    defaults => defaults.UseAmbientTransactionMode(TransactionalWriteMode.AllowImmediateCommit));
                registry.AddMessaging(_ => { });
                registry.AddOutbox(outbox => outbox.UsePostgreSqlStorage(postgres =>
                {
                    postgres.DisableSchemaInitialization();
                    postgres.EnableAmbientTransactionProvider(TransactionalWriteMode.RequireActiveTransaction);
                }));
            })
            .BuildServiceProvider();

        using var scope = provider.CreateScope();
        var participant = scope.ServiceProvider.GetRequiredService<PostgreSqlTransactionalOutboxParticipant>();

        var act = () => participant.ResolveStore();

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*active PostgreSQL transaction*");
    }
}
