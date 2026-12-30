using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Transport.Abstractions;
using LiteBus.Transport.Amqp.Exceptions;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace LiteBus.Transport.Amqp;

/// <summary>
///     Publishes AMQP messages through a shared connection manager.
/// </summary>
public sealed class AmqpPublisher : IAmqpPublisher, ITransportPublisher, IAsyncDisposable
{
    private readonly ITransportCircuitBreakerRegistry _circuitBreakerRegistry;

    private readonly IAmqpConnectionManager _connectionManager;

    private readonly SemaphoreSlim _publishGate = new(1, 1);

    private int _disposeState;

    private IChannel? _publishChannel;

    /// <summary>
    ///     Creates an AMQP publisher using the shared connection manager and circuit breaker registry.
    /// </summary>
    /// <param name="connectionManager">Connection manager used to open publish channels.</param>
    /// <param name="circuitBreakerRegistry">
    ///     Registry that scopes publish resilience by exchange or default-exchange route.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="connectionManager" /> or <paramref name="circuitBreakerRegistry" /> is
    ///     <see langword="null" />.
    /// </exception>
    public AmqpPublisher(
        IAmqpConnectionManager connectionManager,
        ITransportCircuitBreakerRegistry circuitBreakerRegistry)
    {
        ArgumentNullException.ThrowIfNull(connectionManager);
        ArgumentNullException.ThrowIfNull(circuitBreakerRegistry);
        _connectionManager = connectionManager;
        _circuitBreakerRegistry = circuitBreakerRegistry;
    }

    /// <inheritdoc />
    /// <remarks>
    ///     Broker failures increment the exchange circuit. A mandatory publication returned as unroutable throws
    ///     <see cref="AmqpMessageReturnedException" /> and releases the circuit permit. Cancelled attempts release
    ///     the permit. Unexpected failures are traced and rethrown without changing broker resilience state.
    /// </remarks>
    public async Task PublishAsync(AmqpPublishRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Exchange);
        ArgumentNullException.ThrowIfNull(request.RoutingKey);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        using var activity = TransportTracing.StartPublishActivity(new TransportActivityMetadata
        {
            MessagingSystem = TransportMessagingSystems.RabbitMq,
            Destination = request.Exchange,
            Route = request.RoutingKey,
            MessageId = request.MessageId,
            CorrelationId = request.CorrelationId
        });

        var circuitBreaker = _circuitBreakerRegistry.GetPublisherCircuit(GetCircuitDestination(request));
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

        var enteredPublishGate = false;

        try
        {
            await _publishGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            enteredPublishGate = true;

            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);

            var channel = await GetPublishChannelAsync(cancellationToken).ConfigureAwait(false);
            var properties = CreateBasicProperties(request);

            await channel
                .BasicPublishAsync(
                    request.Exchange,
                    request.RoutingKey,
                    request.Mandatory,
                    properties,
                    request.Body,
                    cancellationToken)
                .ConfigureAwait(false);

            circuitBreaker.RecordSuccess(permit);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            circuitBreaker.ReleasePermit(permit);
            throw;
        }
        catch (OperationInterruptedException exception)
        {
            TransportTracing.RecordException(activity, exception);
            circuitBreaker.RecordFailure(permit);
            throw;
        }
        catch (PublishReturnException exception)
        {
            // The broker is reachable and returned a mandatory publication as unroutable: a routing problem, not broker
            // unavailability, so the permit is released rather than counted as a failure that could open the circuit.
            TransportTracing.RecordException(activity, exception);
            circuitBreaker.ReleasePermit(permit);
            throw new AmqpMessageReturnedException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The broker returned the message published to exchange '{exception.Exchange}' with routing key '{exception.RoutingKey}' as unroutable: {exception.ReplyCode} {exception.ReplyText}."),
                exception.Exchange,
                exception.RoutingKey,
                exception.ReplyCode,
                exception.ReplyText,
                exception);
        }
        catch (PublishException exception)
        {
            TransportTracing.RecordException(activity, exception);
            circuitBreaker.RecordFailure(permit);
            throw;
        }
        catch (BrokerUnreachableException exception)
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
        finally
        {
            if (enteredPublishGate)
            {
                _publishGate.Release();
            }
        }
    }

    /// <inheritdoc />
    public Task PublishAsync(TransportPublishRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return PublishAsync(
            new AmqpPublishRequest
            {
                Exchange = request.Destination,
                RoutingKey = request.Route ?? string.Empty,
                Body = request.Body,
                ContentType = request.ContentType,
                ContentEncoding = request.ContentEncoding,
                Persistent = request.Persistent,
                Mandatory = request.Mandatory,
                MessageId = request.MessageId,
                CorrelationId = request.CorrelationId,
                Headers = request.Headers
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.CompareExchange(ref _disposeState, 1, 0) != 0)
        {
            return;
        }

        await _publishGate.WaitAsync().ConfigureAwait(false);

        try
        {
            if (_publishChannel is not null)
            {
                await _publishChannel.DisposeAsync().ConfigureAwait(false);
                _publishChannel = null;
            }
        }
        finally
        {
            _publishGate.Release();
        }
    }

    private async Task<IChannel> GetPublishChannelAsync(CancellationToken cancellationToken)
    {
        if (_publishChannel is { IsOpen: true })
        {
            return _publishChannel;
        }

        if (_publishChannel is not null)
        {
            await _publishChannel.DisposeAsync().ConfigureAwait(false);
            _publishChannel = null;
        }

        _publishChannel = await _connectionManager.CreatePublisherChannelAsync(cancellationToken).ConfigureAwait(false);
        return _publishChannel;
    }

    private static BasicProperties CreateBasicProperties(AmqpPublishRequest request)
    {
        var properties = new BasicProperties
        {
            ContentType = request.ContentType,
            ContentEncoding = request.ContentEncoding,
            DeliveryMode = request.Persistent ? DeliveryModes.Persistent : DeliveryModes.Transient,
            MessageId = request.MessageId,
            CorrelationId = request.CorrelationId,
            Headers = CopyHeaders(request.Headers)
        };

        return properties;
    }

    /// <summary>
    ///     Returns the publisher circuit scope for an AMQP publication.
    /// </summary>
    /// <remarks>
    ///     AMQP reserves the empty exchange name for the default exchange. Its routing key identifies the destination
    ///     queue, so default-exchange publications must not share one unnamed circuit or fail destination validation.
    /// </remarks>
    /// <param name="request">Publication request containing the exchange and routing key.</param>
    /// <returns>The exchange scope, or the routing-key scope when publishing through the default exchange.</returns>
    private static string GetCircuitDestination(AmqpPublishRequest request)
    {
        return request.Exchange.Length == 0
            ? string.Concat("amqp:default:", request.RoutingKey)
            : string.Concat("amqp:exchange:", request.Exchange);
    }

    private static Dictionary<string, object?>? CopyHeaders(IReadOnlyDictionary<string, object?>? headers)
    {
        if (headers is null || headers.Count == 0)
        {
            return null;
        }

        return new Dictionary<string, object?>(headers, StringComparer.Ordinal);
    }
}
