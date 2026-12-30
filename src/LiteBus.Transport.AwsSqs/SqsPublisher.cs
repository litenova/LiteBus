using System;
using System.Threading;
using System.Threading.Tasks;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using LiteBus.Transport.Abstractions;
using LiteBus.Transport.AwsSqs.Exceptions;

namespace LiteBus.Transport.AwsSqs;

/// <summary>
///     Publishes messages to Amazon SQS queues through the shared SQS client.
/// </summary>
public sealed class SqsPublisher : ITransportPublisher
{
    private readonly ITransportCircuitBreakerRegistry _circuitBreakerRegistry;

    private readonly IAmazonSQS _sqsClient;

    /// <summary>
    ///     Creates an SQS publisher using the shared client and circuit breaker registry.
    /// </summary>
    /// <param name="sqsClient">SQS client used to send messages.</param>
    /// <param name="circuitBreakerRegistry">Registry that scopes publish resilience by destination.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="sqsClient" /> or <paramref name="circuitBreakerRegistry" /> is
    ///     <see langword="null" />.
    /// </exception>
    public SqsPublisher(
        IAmazonSQS sqsClient,
        ITransportCircuitBreakerRegistry circuitBreakerRegistry)
    {
        ArgumentNullException.ThrowIfNull(sqsClient);
        ArgumentNullException.ThrowIfNull(circuitBreakerRegistry);
        _sqsClient = sqsClient;
        _circuitBreakerRegistry = circuitBreakerRegistry;
    }

    /// <inheritdoc />
    /// <remarks>
    ///     Broker failures increment the destination circuit. Client-side SDK failures that never reached the broker
    ///     throw <see cref="AwsSqsTransportConfigurationException" /> and release the circuit permit. Cancelled
    ///     attempts release the permit. Unexpected failures are traced and rethrown without changing broker
    ///     resilience state.
    /// </remarks>
    public async Task PublishAsync(TransportPublishRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var activity = TransportTracing.StartPublishActivity(new TransportActivityMetadata
        {
            MessagingSystem = TransportMessagingSystems.AmazonSqs,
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
            var sendRequest = SqsMessageMapper.ToSendMessageRequest(request);

            await _sqsClient.SendMessageAsync(sendRequest, cancellationToken).ConfigureAwait(false);

            circuitBreaker.RecordSuccess(permit);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            circuitBreaker.ReleasePermit(permit);
            throw;
        }
        catch (AmazonSQSException exception)
        {
            TransportTracing.RecordException(activity, exception);
            circuitBreaker.RecordFailure(permit);
            throw;
        }
        catch (AmazonClientException exception) when (IsConfigurationFailure(exception))
        {
            var configurationException = new AwsSqsTransportConfigurationException(
                $"The AWS SQS publish to '{request.Destination}' failed with a client-side error that does not " +
                "indicate broker health. Configure the region explicitly or make it resolvable from the " +
                "environment, shared configuration file, or instance metadata.",
                exception);
            TransportTracing.RecordException(activity, configurationException);
            circuitBreaker.ReleasePermit(permit);
            throw configurationException;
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

    /// <summary>
    ///     Returns whether a publish failure reflects client configuration rather than broker health.
    /// </summary>
    /// <remarks>
    ///     Service responses, including <see cref="AmazonSQSException" />, record a circuit-breaker failure. Only
    ///     client-side SDK failures that never reached the broker bypass it.
    /// </remarks>
    /// <param name="exception">Exception thrown by the publish operation.</param>
    /// <returns><see langword="true" /> for client-side SDK failures; otherwise, <see langword="false" />.</returns>
    internal static bool IsConfigurationFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception is AmazonClientException && exception is not AmazonServiceException;
    }
}
