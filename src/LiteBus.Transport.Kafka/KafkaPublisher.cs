using System;
using System.Threading;
using System.Threading.Tasks;
using Confluent.Kafka;
using LiteBus.Transport.Abstractions;

namespace LiteBus.Transport.Kafka;

/// <summary>
///     Publishes messages to Kafka topics.
/// </summary>
public sealed class KafkaPublisher : ITransportPublisher, IDisposable
{
    private readonly ITransportCircuitBreakerRegistry _circuitBreakerRegistry;

    private readonly IProducer<string, byte[]> _producer;

    /// <summary>
    ///     Creates a Kafka publisher over a producer and a circuit breaker registry.
    /// </summary>
    /// <param name="producer">Kafka producer used to publish records.</param>
    /// <param name="circuitBreakerRegistry">Registry that scopes publish resilience by destination.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="producer" /> or <paramref name="circuitBreakerRegistry" /> is <see langword="null" />.
    /// </exception>
    public KafkaPublisher(
        IProducer<string, byte[]> producer,
        ITransportCircuitBreakerRegistry circuitBreakerRegistry)
    {
        ArgumentNullException.ThrowIfNull(producer);
        ArgumentNullException.ThrowIfNull(circuitBreakerRegistry);
        _producer = producer;
        _circuitBreakerRegistry = circuitBreakerRegistry;
    }

    /// <summary>
    ///     Creates a Kafka publisher over the shared producer owner.
    /// </summary>
    /// <param name="owner">Singleton owner of the shared Kafka producer. The owner flushes and disposes the producer at shutdown.</param>
    /// <param name="circuitBreakerRegistry">Registry that scopes publish resilience by destination.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="owner" /> or <paramref name="circuitBreakerRegistry" /> is <see langword="null" />.
    /// </exception>
    internal KafkaPublisher(
        KafkaProducerOwner owner,
        ITransportCircuitBreakerRegistry circuitBreakerRegistry)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(circuitBreakerRegistry);
        _producer = owner.Producer;
        _circuitBreakerRegistry = circuitBreakerRegistry;
    }

    /// <inheritdoc />
    /// <remarks>
    ///     Disposal does not flush the producer, so dispatch-scope teardown never blocks on a flush.
    ///     <see cref="KafkaProducerOwner" /> flushes and disposes the shared producer once at shutdown.
    /// </remarks>
    public void Dispose()
    {
    }

    /// <inheritdoc />
    /// <remarks>
    ///     <c>ProduceException</c> and <see cref="KafkaException" /> record a circuit failure for the
    ///     destination before rethrowing. Cancellation releases the permit and rethrows. Unexpected failures are
    ///     traced, release the permit, and rethrow.
    /// </remarks>
    public async Task PublishAsync(TransportPublishRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var activity = TransportTracing.StartPublishActivity(new TransportActivityMetadata
        {
            MessagingSystem = TransportMessagingSystems.Kafka,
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
            var message = KafkaMessageMapper.ToKafkaMessage(request);

            await _producer
                .ProduceAsync(request.Destination, message, cancellationToken)
                .ConfigureAwait(false);

            circuitBreaker.RecordSuccess(permit);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            circuitBreaker.ReleasePermit(permit);
            throw;
        }
        catch (ProduceException<string, byte[]> exception)
        {
            TransportTracing.RecordException(activity, exception);
            circuitBreaker.RecordFailure(permit);
            throw;
        }
        catch (KafkaException exception)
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
