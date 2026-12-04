using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Storage.Sqlite;
using LiteBus.Outbox.Storage.Sqlite.Exceptions;
using LiteBus.Runtime.Abstractions.Hosting;
using LiteBus.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.UnitTests.StorageDefaults;

public sealed class SqliteStorageDefaultsTests
{
    [Fact]
    public void OutboxBridge_WithNoSettings_UsesSharedDefaults()
    {
        using var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.UseSqliteDefaults("Data Source=:memory:");
                registry.AddMessaging(_ => { });
                registry.AddOutbox(outbox => outbox.UseSqliteStorage(_ => { }));
            })
            .BuildServiceProvider();

        var shared = provider.GetRequiredService<SqliteStorageDefaults>();
        var registration = provider.GetRequiredService<SqliteOutboxStoreRegistration>();

        registration.ConnectionFactory.Should().BeSameAs(shared.ConnectionFactory);
        provider.GetRequiredService<IOutboxStore>().Should().NotBeNull();
    }

    [Fact]
    public void OutboxBridge_WithOwnConnectionString_KeepsIt()
    {
        using var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.UseSqliteDefaults("Data Source=:memory:");
                registry.AddMessaging(_ => { });
                registry.AddOutbox(outbox => outbox.UseSqliteStorage(sqlite =>
                    sqlite.UseConnectionString("Data Source=:memory:")));
            })
            .BuildServiceProvider();

        var shared = provider.GetRequiredService<SqliteStorageDefaults>();
        var registration = provider.GetRequiredService<SqliteOutboxStoreRegistration>();

        registration.ConnectionFactory.Should().NotBeSameAs(shared.ConnectionFactory);
    }

    [Fact]
    public void OutboxBridge_WithNoSettingsAndNoDefaults_Throws()
    {
        var act = () => new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddOutbox(outbox => outbox.UseSqliteStorage(_ => { }));
            })
            .BuildServiceProvider();

        act.Should().Throw<OutboxSqliteStorageConfigurationException>()
            .WithMessage("*UseSqliteDefaults*");
    }

    [Fact]
    public void OutboxBridge_WithDefaultsRegisteredAfterBridge_StillUsesSharedDefaults()
    {
        using var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddOutbox(outbox => outbox.UseSqliteStorage(_ => { }));
                registry.UseSqliteDefaults("Data Source=:memory:");
            })
            .BuildServiceProvider();

        var shared = provider.GetRequiredService<SqliteStorageDefaults>();
        var registration = provider.GetRequiredService<SqliteOutboxStoreRegistration>();

        registration.ConnectionFactory.Should().BeSameAs(shared.ConnectionFactory);
    }

    [Fact]
    public void SharedDefaults_WithSchemaDisabled_SkipsBridgeInitializer()
    {
        using var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.UseSqliteDefaults("Data Source=:memory:", defaults => defaults.DisableSchemaInitialization());
                registry.AddMessaging(_ => { });
                registry.AddOutbox(outbox => outbox.UseSqliteStorage(_ => { }));
            })
            .BuildServiceProvider();

        var manifest = provider.GetRequiredService<LiteBusHostManifest>();

        manifest.StartupTasks.Should().NotContain(typeof(SqliteOutboxSchemaInitializer));
    }

    [Fact]
    public void SharedDefaults_WithSchemaEnabled_RegistersBridgeInitializer()
    {
        using var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.UseSqliteDefaults("Data Source=:memory:");
                registry.AddMessaging(_ => { });
                registry.AddOutbox(outbox => outbox.UseSqliteStorage(_ => { }));
            })
            .BuildServiceProvider();

        var manifest = provider.GetRequiredService<LiteBusHostManifest>();

        manifest.StartupTasks.Should().Contain(typeof(SqliteOutboxSchemaInitializer));
    }

    [Fact]
    public void OutboxBridge_WithSharedImmediateCommit_AllowsResolveWithoutTransaction()
    {
        using var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.UseSqliteDefaults(
                    "Data Source=:memory:",
                    defaults => defaults.UseAmbientTransactionMode(SqliteTransactionalWriteMode.AllowImmediateCommit));
                registry.AddMessaging(_ => { });
                registry.AddOutbox(outbox => outbox.UseSqliteStorage(sqlite =>
                {
                    sqlite.DisableSchemaInitialization();
                    sqlite.EnableAmbientTransactionProvider();
                }));
            })
            .BuildServiceProvider();

        using var scope = provider.CreateScope();
        var participant = scope.ServiceProvider.GetRequiredService<SqliteTransactionalOutboxParticipant>();

        var act = () => participant.ResolveStore();

        act.Should().NotThrow();
    }

    [Fact]
    public void OutboxBridge_WithExplicitRequireMode_KeepsItDespiteSharedImmediateCommit()
    {
        using var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.UseSqliteDefaults(
                    "Data Source=:memory:",
                    defaults => defaults.UseAmbientTransactionMode(SqliteTransactionalWriteMode.AllowImmediateCommit));
                registry.AddMessaging(_ => { });
                registry.AddOutbox(outbox => outbox.UseSqliteStorage(sqlite =>
                {
                    sqlite.DisableSchemaInitialization();
                    sqlite.EnableAmbientTransactionProvider(SqliteTransactionalWriteMode.RequireActiveTransaction);
                }));
            })
            .BuildServiceProvider();

        using var scope = provider.CreateScope();
        var participant = scope.ServiceProvider.GetRequiredService<SqliteTransactionalOutboxParticipant>();

        var act = () => participant.ResolveStore();

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*active SQLite transaction*");
    }
}
