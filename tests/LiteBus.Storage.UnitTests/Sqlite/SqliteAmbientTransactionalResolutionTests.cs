using System;
using System.Linq;
using System.Threading.Tasks;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Storage.Sqlite;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.UnitTests.Sqlite;

/// <summary>
///     Verifies lazy SQLite ambient transactional outbox resolution and strict failure on write without an active transaction.
/// </summary>
public sealed class SqliteAmbientTransactionalResolutionTests
{
    [Fact]
    public async Task OutboxAmbientRoute_WhenNoTransactionActive_ShouldResolveButThrowOnEnqueue()
    {
        var services = new ServiceCollection();

        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });
            registry.AddOutbox(outbox => outbox.UseSqliteStorage(sqlite =>
            {
                sqlite.UseConnectionString("Data Source=:memory:");
                sqlite.DisableSchemaInitialization();
                sqlite.EnableAmbientTransactionProvider(SqliteTransactionalWriteMode.RequireActiveTransaction);
            }));
        });

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var outbox = scope.ServiceProvider.GetService<ITransactionalOutbox>();
        outbox.Should().NotBeNull();

        var act = () => outbox!.EnqueueAsync(OutboxEnqueueItem.From(new object()));
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*active SQLite transaction*");
    }

    [Fact]
    public void OutboxAmbientRoute_WhenEnvelopeFactoryMissing_ShouldThrowDependencyResolutionException()
    {
        var services = new ServiceCollection();

        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });
            registry.AddOutbox(outbox => outbox.UseSqliteStorage(sqlite =>
            {
                sqlite.UseConnectionString("Data Source=:memory:");
                sqlite.DisableSchemaInitialization();
                sqlite.EnableAmbientTransactionProvider(SqliteTransactionalWriteMode.AllowImmediateCommit);
            }));
        });

        var descriptor = services.FirstOrDefault(d => d.ServiceType == typeof(IOutboxEnvelopeFactory));
        descriptor.Should().NotBeNull();
        services.Remove(descriptor!);

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var act = () => scope.ServiceProvider.GetService(typeof(ITransactionalOutbox));

        act.Should().Throw<LiteBusDependencyResolutionException>()
            .Which.ServiceType.Should().Be<IOutboxEnvelopeFactory>();
    }
}
