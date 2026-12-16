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
    /// <summary>
    ///     Gets the registry that scopes publish resilience by destination.
    /// </summary>
    private readonly ITransportCircuitBreakerRegistry _circuitBreakerRegistry;

    /// <summary>
    ///     Gets the shared Service Bus client used to create senders.
    /// </summary>
    private readonly ServiceBusClient _client;

    /// <summary>
    ///     Gets the senders cached per destination name.
    /// </summary>
    private readonly ConcurrentDictionary<string, ServiceBusSender> _senders =
        new(StringComparer.Ordinal);

    /// <summary>
    ///     Tracks whether disposal has started.
    /// </summary>
    private int _disposed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AzureServiceBusPublisher" /> class.
    /// </summary>
    /// <param name="client">The shared Service Bus client used to create senders.</param>
    /// <param name="circuitBreakerRegistry">The registry that scopes publish resilience by destination.</param>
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
    ///     Releases cached senders using the synchronous disposal path required by dependency injection scopes.
    /// </summary>
    /// <remarks>
    ///     Dispose runs once at container disposal because the publisher is registered as a singleton, so a sender
    ///     close failure, timeout, or cancellation must not fail host shutdown. The asynchronous close is bounded
    ///     with a timeout and close errors are not propagated.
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

    /// <summary>
    ///     Disposes a cached sender while suppressing expected teardown failures so remaining senders still close.
    /// </summary>
    /// <param name="sender">The sender instance to dispose.</param>
    /// <returns>A value task that completes when the sender disposal attempt finishes.</returns>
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
    ///     <see cref="ServiceBusException" /> is handled explicitly so broker failures increment the destination
    ///     circuit. Unexpected application failures are traced and rethrown without changing broker resilience state.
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
