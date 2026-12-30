using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using LiteBus.Transport.Abstractions;

namespace LiteBus.Transport.InMemory;

/// <summary>
///     Publishes transport messages into the in-memory channel broker.
/// </summary>
public sealed class InMemoryPublisher : ITransportPublisher
{
    private readonly InMemoryTransportBroker _broker;

    private readonly ITransportCircuitBreakerRegistry _circuitBreakerRegistry;

    /// <summary>
    ///     Creates an in-memory publisher over a shared broker and a circuit breaker registry.
    /// </summary>
    /// <param name="broker">Shared broker receiving published deliveries.</param>
    /// <param name="circuitBreakerRegistry">Registry that scopes publish resilience by destination.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="broker" /> or <paramref name="circuitBreakerRegistry" /> is <see langword="null" />.
    /// </exception>
    public InMemoryPublisher(
        InMemoryTransportBroker broker,
        ITransportCircuitBreakerRegistry circuitBreakerRegistry)
    {
        ArgumentNullException.ThrowIfNull(broker);
        ArgumentNullException.ThrowIfNull(circuitBreakerRegistry);
        _broker = broker;
        _circuitBreakerRegistry = circuitBreakerRegistry;
    }

    /// <inheritdoc />
    /// <remarks>
    ///     <see cref="ChannelClosedException" /> records a circuit failure for the destination before rethrowing.
    ///     Cancellation releases the permit and rethrows. Unexpected failures are traced, release the permit, and
    ///     rethrow.
    /// </remarks>
    public async Task PublishAsync(TransportPublishRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var activity = TransportTracing.StartPublishActivity(new TransportActivityMetadata
        {
            MessagingSystem = TransportMessagingSystems.LiteBusInMemory,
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
            var endpoint = _broker.GetOrCreateEndpoint(request.Destination);

            var delivery = new InMemoryPendingDelivery
            {
                Body = request.Body,
                Headers = CopyHeaders(request.Headers),
                Destination = request.Destination,
                Route = request.Route,
                MessageId = request.MessageId,
                CorrelationId = request.CorrelationId
            };

            await endpoint.EnqueueAsync(delivery, cancellationToken).ConfigureAwait(false);
            circuitBreaker.RecordSuccess(permit);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            circuitBreaker.ReleasePermit(permit);
            throw;
        }
        catch (ChannelClosedException exception)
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

    private static Dictionary<string, object?> CopyHeaders(IReadOnlyDictionary<string, object?>? headers)
    {
        if (headers is null || headers.Count == 0)
        {
            return new Dictionary<string, object?>(StringComparer.Ordinal);
        }

        return new Dictionary<string, object?>(headers, StringComparer.Ordinal);
    }
}
