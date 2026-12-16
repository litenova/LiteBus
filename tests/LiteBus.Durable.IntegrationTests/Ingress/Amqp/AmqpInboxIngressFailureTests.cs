using System.Text;
using System.Text.Json;
using LiteBus.Commands;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Inbox.Abstractions;
using LiteBus.Inbox.Dispatch.Amqp;
using LiteBus.Inbox.Storage.InMemory;
using LiteBus.Messaging;
using LiteBus.Testing;
using LiteBus.Transport;
using LiteBus.Transport.Abstractions;
using LiteBus.Transport.Amqp;
using LiteBus.Transport.IntegrationTesting;
using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;
using LiteBus.Inbox;

namespace LiteBus.Durable.IntegrationTests.Ingress.Amqp;

/// <summary>
///     Tests AMQP inbox ingress failure acknowledgement behavior.
/// </summary>
[Trait("Category", TransportTestTraits.Docker)]
public sealed class AmqpInboxIngressFailureTests : LiteBusTestBase
{
    /// <summary>
    ///     Verifies that an unknown contract is discarded without requeue and does not reach the inbox store.
    /// </summary>
    /// <returns>A task that completes when the acknowledgement assertion succeeds.</returns>
    [SkippableFact]
    public async Task UnknownContract_ShouldNackWithoutRequeueAndSkipStore()
    {
        var fixture = new RabbitMqBrokerFixture();
        await fixture.InitializeAsync().ConfigureAwait(false);

        try
        {
            DockerTestGate.EnsureBrokerAvailable(fixture.IsAvailable, "RabbitMQ");
            Skip.IfNot(fixture.IsAvailable, DockerTestGate.DockerRequiredMessage);

            var queueName = CreateQueueName();
            var provider = BuildProvider(fixture.ConnectionOptions, queueName, 100);
            await using (provider.ConfigureAwait(false))
            {
                await StartIngressAsync(provider).ConfigureAwait(false);

                await PublishAsync(
                    fixture.ConnectionOptions,
                    queueName,
                    "{}",
                    "unknown.contract",
                    "1").ConfigureAwait(false);


                await WaitForQueueDepthAsync(fixture.ConnectionOptions, queueName, 0, TimeSpan.FromSeconds(15)).ConfigureAwait(false);

                var pending = await CountPendingInboxRowsAsync(provider).ConfigureAwait(false);
                pending.Should().Be(0);
            }
        }
        finally
        {
            await fixture.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that invalid JSON is discarded without requeue and does not reach the inbox store.
    /// </summary>
    /// <returns>A task that completes when the acknowledgement assertion succeeds.</returns>
    [SkippableFact]
    public async Task InvalidJson_ShouldNackWithoutRequeueAndSkipStore()
    {
        var fixture = new RabbitMqBrokerFixture();
        await fixture.InitializeAsync().ConfigureAwait(false);

        try
        {
            DockerTestGate.EnsureBrokerAvailable(fixture.IsAvailable, "RabbitMQ");
            Skip.IfNot(fixture.IsAvailable, DockerTestGate.DockerRequiredMessage);

            var queueName = CreateQueueName();
            var provider = BuildProvider(fixture.ConnectionOptions, queueName, 100);
            await using (provider.ConfigureAwait(false))
            {
                await StartIngressAsync(provider).ConfigureAwait(false);

                await PublishAsync(
                    fixture.ConnectionOptions,
                    queueName,
                    "{not-valid-json",
                    "orders.commands.ship",
                    "1").ConfigureAwait(false);


                await WaitForQueueDepthAsync(fixture.ConnectionOptions, queueName, 0, TimeSpan.FromSeconds(15)).ConfigureAwait(false);

                var pending = await CountPendingInboxRowsAsync(provider).ConfigureAwait(false);
                pending.Should().Be(0);
            }
        }
        finally
        {
            await fixture.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that a store capacity failure is discarded without requeue when requeue on failure is disabled.
    /// </summary>
    /// <remarks>
    ///     The capacity failure surfaces as an <see cref="LiteBus.Inbox.Abstractions.Exceptions.InboxStorageException" />, which the acknowledgement policy
    ///     treats as a transient outage that requeues while requeue on failure is enabled. This test disables
    ///     requeue on failure, so the delivery is discarded instead.
    /// </remarks>
    /// <returns>A task that completes when the acknowledgement assertion succeeds.</returns>
    [SkippableFact]
    public async Task StoreFull_ShouldNackWithoutRequeueWhenCapacityExceeded()
    {
        var fixture = new RabbitMqBrokerFixture();
        await fixture.InitializeAsync().ConfigureAwait(false);

        try
        {
            DockerTestGate.EnsureBrokerAvailable(fixture.IsAvailable, "RabbitMQ");
            Skip.IfNot(fixture.IsAvailable, DockerTestGate.DockerRequiredMessage);

            var queueName = CreateQueueName();
            var provider = BuildProvider(fixture.ConnectionOptions, queueName, 1, requeueOnFailure: false);
            await using (provider.ConfigureAwait(false))
            {
                await StartIngressAsync(provider).ConfigureAwait(false);

                var inbox = provider.GetRequiredService<IInbox>();
                await inbox.AcceptAsync(new ShipOrderCommand { OrderId = Guid.NewGuid() }).ConfigureAwait(false);

                await PublishAsync(
                    fixture.ConnectionOptions,
                    queueName,
                    JsonSerializer.Serialize(new ShipOrderCommand { OrderId = Guid.NewGuid() }),
                    "orders.commands.ship",
                    "1").ConfigureAwait(false);


                await WaitForQueueDepthAsync(fixture.ConnectionOptions, queueName, 0, TimeSpan.FromSeconds(15)).ConfigureAwait(false);

                var pending = await CountPendingInboxRowsAsync(provider).ConfigureAwait(false);
                pending.Should().Be(1);
            }
        }
        finally
        {
            await fixture.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static ServiceProvider BuildProvider(
        AmqpConnectionOptions connectionOptions,
        string queueName,
        int inboxCapacity,
        bool requeueOnFailure = true)
    {
        var services = new ServiceCollection();
        services.AddSingleton(new CommandRecorder());

        services.AddLiteBus(registry =>
        {
            registry.Modules.Register(new AmqpTransportModule(connectionOptions));
            registry.AddMessaging(_ =>
            {
            });

            registry.AddCommands(module =>
            {
                module.Register<ShipOrderCommand>();
                module.Register<ShipOrderCommandHandler>();
            });

            registry.AddInbox(inbox =>
            {
                inbox.Contracts.Register<ShipOrderCommand>("orders.commands.ship");

                inbox.UseInMemoryStorage(builder => builder.UseOptions(new InMemoryInboxStoreOptions
                {
                    Capacity = inboxCapacity
                }));

                inbox.UseAmqpDispatch(_ =>
                {
                });

                inbox.UseAmqpIngress(ingress =>
                {
                    ingress.UseOptions(new AmqpInboxIngressOptions
                    {
                        QueueName = queueName,
                        PrefetchCount = 1,
                        RequeueOnFailure = requeueOnFailure
                    });
                });
            });
        });

        return services.BuildServiceProvider();
    }

    private static async Task StartIngressAsync(ServiceProvider provider)
    {
        using var runCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await LiteBusHostedServiceExtensions.StartLiteBusHostedServicesAsync(provider, runCts.Token).ConfigureAwait(false);
        await Task.Delay(TimeSpan.FromSeconds(2), runCts.Token).ConfigureAwait(false);
    }

    private static async Task PublishAsync(
        AmqpConnectionOptions connectionOptions,
        string queueName,
        string body,
        string contractName,
        string contractVersion)
    {
        var manager = new AmqpConnectionManager(connectionOptions);
        await using (manager.ConfigureAwait(false))
        {
            var publisher = new AmqpPublisher(manager, new TransportCircuitBreakerRegistry());

            await publisher.PublishAsync(new AmqpPublishRequest
            {
                Exchange = string.Empty,
                RoutingKey = queueName,
                Body = Encoding.UTF8.GetBytes(body),
                Headers = new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    [TransportHeaders.MessageId] = Guid.NewGuid().ToString(),
                    [TransportHeaders.ContractName] = contractName,
                    [TransportHeaders.ContractVersion] = contractVersion
                }
            }).ConfigureAwait(false);

        }
    }

    private static async Task WaitForQueueDepthAsync(
        AmqpConnectionOptions connectionOptions,
        string queueName,
        uint expectedCount,
        TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;

        while (DateTime.UtcNow < deadline)
        {
            var count = await GetQueueDepthAsync(connectionOptions, queueName).ConfigureAwait(false);

            if (count == expectedCount)
            {
                return;
            }

            await Task.Delay(200).ConfigureAwait(false);
        }

        var actual = await GetQueueDepthAsync(connectionOptions, queueName).ConfigureAwait(false);
        actual.Should().Be(expectedCount, $"queue '{queueName}' should reach depth {expectedCount} within {timeout}");
    }

    private static async Task<uint> GetQueueDepthAsync(AmqpConnectionOptions connectionOptions, string queueName)
    {
        var uri = connectionOptions.Uri ??
                  new Uri(
                      $"amqp://{Uri.EscapeDataString(connectionOptions.UserName)}:{Uri.EscapeDataString(connectionOptions.Password)}@{connectionOptions.HostName}:{connectionOptions.Port}{connectionOptions.VirtualHost}");

        var factory = new ConnectionFactory { Uri = uri };
        var connection = await factory.CreateConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var channel = await connection.CreateChannelAsync().ConfigureAwait(false);
            await using (channel.ConfigureAwait(false))
            {
                var declare = await channel.QueueDeclarePassiveAsync(queueName).ConfigureAwait(false);
                return declare.MessageCount;
            }
        }
    }

    private static async Task<int> CountPendingInboxRowsAsync(ServiceProvider provider)
    {
        var leaseStore = provider.GetRequiredService<IInboxLeaseStore>();

        var leased = await leaseStore.LeasePendingAsync(new InboxLeaseRequest
        {
            BatchSize = 100,
            LeaseOwner = "ingress-failure-test",
            Now = DateTimeOffset.UtcNow,
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        return leased.Count;
    }

    private static string CreateQueueName()
    {
        return $"litebus.inbox.ingress.failures.{Guid.NewGuid():N}";
    }
}
