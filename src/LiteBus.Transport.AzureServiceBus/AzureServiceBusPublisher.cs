using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Azure.Messaging.ServiceBus;
using LiteBus.Transport.Abstractions;

namespace LiteBus.Transport.AzureServiceBus;

/// <summary>
///     Publishes messages to Azure Service Bus queues or topics.
/// </summary>
public sealed class AzureServiceBusPublisher : ITransportPublisher, IDisposable, IAsyncDisposable
{
    private readonly ITransportCircuitBreakerRegistry _circuitBreakerRegistry;

    private readonly ServiceBusClient _client;

    private readonly ConcurrentDictionary<string, ServiceBusSender> _senders =
        new(StringComparer.Ordinal);

    private int _disposed;

    /// <summary>
    ///     Creates a Service Bus publisher using the shared client and circuit breaker registry.
    /// </summary>
    /// <param name="client">Shared Service Bus client used to create senders.</param>
    /// <param name="circuitBreakerRegistry">Registry that scopes publish resilience by destination.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="client" /> or <paramref name="circuitBreakerRegistry" /> is
    ///     <see langword="null" />.
    /// </exception>
    public AzureServiceBusPublisher(
        ServiceBusClient client,
        ITransportCircuitBreakerRegistry circuitBreakerRegistry)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(circuitBreakerRegistry);
        _client = client;
        _circuitBreakerRegistry = circuitBreakerRegistry;
    }

    /// <summary>
    ///     Releases cached senders through the synchronous disposal path.
    /// </summary>
    /// <remarks>
    ///     Runs once at container disposal. The asynchronous close is bounded by a five-second timeout. Close
    ///     failures, timeouts, and cancellation during shutdown are ignored so host shutdown does not fail.
    /// </remarks>
    public void Dispose()
    {
        try
        {
            DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        }
        catch (TimeoutException)
        {
            // Bounded teardown: a slow broker close must not block container disposal.
        }
        catch (ServiceBusException)
        {
            // A sender close failure must not fail container disposal.
        }
        catch (ObjectDisposedException)
        {
            // A prior disposal already released the cached senders.
        }
        catch (OperationCanceledException)
        {
            // A cancellation during shutdown must not fail container disposal.
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        foreach (var entry in _senders.ToArray())
        {
            if (_senders.TryRemove(entry))
            {
                await DisposeSenderAsync(entry.Value).ConfigureAwait(false);
            }
        }

        _senders.Clear();
    }

    private static async ValueTask DisposeSenderAsync(ServiceBusSender sender)
    {
        try
        {
            await sender.DisposeAsync().ConfigureAwait(false);
        }
        catch (ServiceBusException)
        {
            // A sender close failure must not prevent disposing remaining senders or fail host shutdown.
        }
        catch (ObjectDisposedException)
        {
            // A prior or concurrent teardown already disposed this sender.
        }
        catch (OperationCanceledException)
        {
            // A cancellation during shutdown must not prevent disposing remaining senders.
        }
    }

    /// <inheritdoc />
    /// <remarks>
    ///     Broker failures increment the destination circuit. Cancelled attempts release the circuit permit.
    ///     Unexpected failures are traced and rethrown without changing broker resilience state.
    /// </remarks>
    public async Task PublishAsync(TransportPublishRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        using var activity = TransportTracing.StartPublishActivity(new TransportActivityMetadata
        {
            MessagingSystem = TransportMessagingSystems.ServiceBus,
            Destination = request.Destination,
            Route = request.Route,
            MessageId = request.MessageId,
            CorrelationId = request.CorrelationId
        });

        var circuitBreaker = _circuitBreakerRegistry.GetPublisherCircuit(request.Destination);
        TransportCircuitBreakerPermit permit;

        try
        {
            permit = circuitBreaker.AcquirePermit();
        }
        catch (TransportCircuitBreakerOpenException exception)
        {
            TransportTracing.RecordException(activity, exception);
            throw;
        }

        try
        {
            var sender = _senders.GetOrAdd(
                request.Destination,
                static (destination, client) => client.CreateSender(destination),
                _client);

            if (Volatile.Read(ref _disposed) != 0)
            {
                if (_senders.TryRemove(KeyValuePair.Create(request.Destination, sender)))
                {
                    await DisposeSenderAsync(sender).ConfigureAwait(false);
                }

                throw new ObjectDisposedException(GetType().FullName);
            }

            var message = AzureServiceBusMessageMapper.ToServiceBusMessage(request);

            await sender.SendMessageAsync(message, cancellationToken).ConfigureAwait(false);

            circuitBreaker.RecordSuccess(permit);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            circuitBreaker.ReleasePermit(permit);
            throw;
        }
        catch (ServiceBusException exception)
        {
            TransportTracing.RecordException(activity, exception);
            circuitBreaker.RecordFailure(permit);
            throw;
        }
#pragma warning disable CA1031 // Last-resort publish boundary traces unexpected failures before rethrowing.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            TransportTracing.RecordException(activity, exception);
            circuitBreaker.ReleasePermit(permit);
            throw;
        }
    }
}
