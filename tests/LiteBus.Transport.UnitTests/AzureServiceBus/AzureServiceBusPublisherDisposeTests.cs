using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using Azure.Messaging.ServiceBus;
using LiteBus.Transport;
using LiteBus.Transport.Abstractions;
using LiteBus.Transport.AzureServiceBus;

namespace LiteBus.Transport.UnitTests.AzureServiceBus;

/// <summary>
///     Verifies Azure Service Bus publisher synchronous disposal swallows shutdown cancellations.
/// </summary>
public sealed class AzureServiceBusPublisherDisposeTests
{
    /// <summary>
    ///     Verifies a cancellation during sender close does not escape synchronous disposal.
    /// </summary>
    /// <returns>A task that completes when disposal has been verified.</returns>
    [Fact]
    public async Task Dispose_WhenSenderCloseIsCanceled_ShouldCompleteWithoutThrowing()
    {
        const string connectionString = "Endpoint=sb://example.servicebus.windows.net/;SharedAccessKeyName=test;SharedAccessKey=key";
        var client = new ServiceBusClient(connectionString);
        await using (client.ConfigureAwait(false))
        {
            var publisher = new AzureServiceBusPublisher(client, new TransportCircuitBreakerRegistry());
            var senders = (ConcurrentDictionary<string, ServiceBusSender>) typeof(AzureServiceBusPublisher)
                .GetField("_senders", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(publisher)!;
            senders["orders"] = new CancelledSender();

            var act = () => publisher.Dispose();

            act.Should().NotThrow();
        }
    }

    /// <summary>
    ///     Verifies a per-sender failure during <see cref="AzureServiceBusPublisher.DisposeAsync" /> does not abort
    ///     disposing remaining senders or clearing the cache.
    /// </summary>
    /// <returns>A task that completes when disposal has been verified.</returns>
    [Fact]
    public async Task DisposeAsync_WhenOneSenderThrows_ShouldDisposeRemainingSendersAndClearCache()
    {
        const string connectionString = "Endpoint=sb://example.servicebus.windows.net/;SharedAccessKeyName=test;SharedAccessKey=key";
        var client = new ServiceBusClient(connectionString);
        await using (client.ConfigureAwait(false))
        {
            var publisher = new AzureServiceBusPublisher(client, new TransportCircuitBreakerRegistry());
            var senders = (ConcurrentDictionary<string, ServiceBusSender>) typeof(AzureServiceBusPublisher)
                .GetField("_senders", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(publisher)!;

            var healthySender = new TrackingSender();
            senders["failing"] = new FaultingSender();
            senders["canceled"] = new CancelledSender();
            senders["healthy"] = healthySender;

            await publisher.DisposeAsync().ConfigureAwait(false);

            healthySender.IsDisposed.Should().BeTrue();
            senders.Should().BeEmpty();
        }
    }

    /// <summary>
    ///     Verifies publishing after disposal fails immediately without acquiring a circuit breaker permit or creating
    ///     a sender.
    /// </summary>
    /// <returns>A task that completes when the assertion finishes.</returns>
    [Fact]
    public async Task PublishAsync_WhenAlreadyDisposed_ShouldThrowObjectDisposedWithoutAcquiringPermitOrCreatingSender()
    {
        var client = new FakeServiceBusClient(_ => new TrackingSender());
        await using (client.ConfigureAwait(false))
        {
            var registry = new RecordingCircuitBreakerRegistry();
            var publisher = new AzureServiceBusPublisher(client, registry);

            await publisher.DisposeAsync().ConfigureAwait(false);

            var request = new TransportPublishRequest
            {
                Destination = "orders",
                Body = Encoding.UTF8.GetBytes("payload")
            };

            var act = () => publisher.PublishAsync(request);

            await act.Should().ThrowAsync<ObjectDisposedException>().ConfigureAwait(false);
            client.CreateSenderCount.Should().Be(0);
            registry.CircuitBreaker.AcquirePermitCount.Should().Be(0);
        }
    }

    /// <summary>
    ///     Verifies a concurrent disposal racing with sender creation disposes the newly created sender, releases
    ///     the circuit breaker permit, and throws <see cref="ObjectDisposedException" />.
    /// </summary>
    /// <returns>A task that completes when the race test finishes.</returns>
    [Fact]
    public async Task PublishAsync_WhenDisposeRacesWithSenderCreation_ShouldDisposeCreatedSenderAndThrowObjectDisposed()
    {
        var createdSender = new TrackingSender();
        AzureServiceBusPublisher? publisher = null;
        var client = new FakeServiceBusClient(_ =>
        {
            Task.Run(async () => await publisher!.DisposeAsync().ConfigureAwait(false)).GetAwaiter().GetResult();
            return createdSender;
        });

        await using (client.ConfigureAwait(false))
        {
            var registry = new RecordingCircuitBreakerRegistry();
            publisher = new AzureServiceBusPublisher(client, registry);
            var senders = (ConcurrentDictionary<string, ServiceBusSender>) typeof(AzureServiceBusPublisher)
                .GetField("_senders", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(publisher)!;

            var request = new TransportPublishRequest
            {
                Destination = "orders",
                Body = Encoding.UTF8.GetBytes("payload")
            };

            var act = () => publisher.PublishAsync(request);

            await act.Should().ThrowAsync<ObjectDisposedException>().ConfigureAwait(false);
            createdSender.IsDisposed.Should().BeTrue();
            createdSender.SendCount.Should().Be(0);
            senders.Should().BeEmpty();
            registry.CircuitBreaker.AcquirePermitCount.Should().Be(1);
            registry.CircuitBreaker.ReleasePermitCount.Should().Be(1);
            registry.CircuitBreaker.RecordSuccessCount.Should().Be(0);
            registry.CircuitBreaker.RecordFailureCount.Should().Be(0);
        }
    }

    private sealed class CancelledSender : ServiceBusSender
    {
#pragma warning disable CA2215 // The double simulates a close failure; its mocking base has no connection to close.
        public override async ValueTask DisposeAsync()
#pragma warning restore CA2215
        {
            await Task.CompletedTask.ConfigureAwait(false);
            throw new OperationCanceledException("Simulated cancellation during shutdown.");
        }
    }

    private sealed class FaultingSender : ServiceBusSender
    {
#pragma warning disable CA2215 // The double simulates a broker close failure; its mocking base has no connection to close.
        public override async ValueTask DisposeAsync()
#pragma warning restore CA2215
        {
            await Task.CompletedTask.ConfigureAwait(false);
            throw new ServiceBusException(
                "Simulated close failure.",
                ServiceBusFailureReason.ServiceCommunicationProblem,
                "failing",
                null);
        }
    }

    private sealed class TrackingSender : ServiceBusSender
    {
        public bool IsDisposed { get; private set; }

        public int SendCount { get; private set; }

        public override Task SendMessageAsync(
            ServiceBusMessage message,
            CancellationToken cancellationToken = default)
        {
            SendCount++;
            return Task.CompletedTask;
        }

#pragma warning disable CA2215 // The double tracks disposal without a live connection.
        public override ValueTask DisposeAsync()
#pragma warning restore CA2215
        {
            IsDisposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeServiceBusClient : ServiceBusClient
    {
        private readonly Func<string, ServiceBusSender> _createSender;

        public FakeServiceBusClient(Func<string, ServiceBusSender> createSender)
            : base("Endpoint=sb://example.servicebus.windows.net/;SharedAccessKeyName=test;SharedAccessKey=key")
        {
            _createSender = createSender;
        }

        public int CreateSenderCount { get; private set; }

        public override ServiceBusSender CreateSender(string queueOrTopicName)
        {
            CreateSenderCount++;
            return _createSender(queueOrTopicName);
        }
    }

    private sealed class RecordingCircuitBreakerRegistry : ITransportCircuitBreakerRegistry
    {
        public RecordingCircuitBreaker CircuitBreaker { get; } = new();

        public bool IsAnyOpen => CircuitBreaker.IsOpen;

        public long FailureCount => CircuitBreaker.FailureCount;

        public ITransportCircuitBreaker GetPublisherCircuit(string destination)
        {
            return CircuitBreaker;
        }
    }

    private sealed class RecordingCircuitBreaker : ITransportCircuitBreaker
    {
        private readonly TransportCircuitBreaker _inner = new();

        public int AcquirePermitCount { get; private set; }

        public int RecordSuccessCount { get; private set; }

        public int RecordFailureCount { get; private set; }

        public int ReleasePermitCount { get; private set; }

        public bool IsOpen => _inner.IsOpen;

        public int FailureCount => _inner.FailureCount;

        public TransportCircuitBreakerPermit AcquirePermit()
        {
            AcquirePermitCount++;
            return _inner.AcquirePermit();
        }

        public void RecordSuccess(TransportCircuitBreakerPermit permit)
        {
            RecordSuccessCount++;
            _inner.RecordSuccess(permit);
        }

        public void RecordFailure(TransportCircuitBreakerPermit permit)
        {
            RecordFailureCount++;
            _inner.RecordFailure(permit);
        }

        public void ReleasePermit(TransportCircuitBreakerPermit permit)
        {
            ReleasePermitCount++;
            _inner.ReleasePermit(permit);
        }
    }
}
