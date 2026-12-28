using System;
using System.Threading;
using System.Threading.Tasks;
using Azure.Messaging.ServiceBus;
using LiteBus.Runtime.Abstractions.Diagnostics;

namespace LiteBus.Transport.AzureServiceBus;

/// <summary>
///     Verifies Azure Service Bus connectivity by peeking a configured queue or subscription without settling messages.
/// </summary>
public sealed class AzureServiceBusConnectivityDiagnosticCheck : IDiagnosticCheck
{
    private readonly ServiceBusClient _client;

    private readonly AzureServiceBusTransportOptions _options;

    /// <summary>
    ///     Creates a Service Bus connectivity check from the shared client and transport options.
    /// </summary>
    /// <param name="client">Shared Service Bus client used to create a diagnostic receiver.</param>
    /// <param name="options">Transport settings containing the diagnostic target.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="client" /> or <paramref name="options" /> is <see langword="null" />.
    /// </exception>
    public AzureServiceBusConnectivityDiagnosticCheck(
        ServiceBusClient client,
        AzureServiceBusTransportOptions options)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);
        _client = client;
        _options = options;
    }

    /// <inheritdoc />
    public string Name => "transport.azure_service_bus.connectivity";

    /// <inheritdoc />
    /// <remarks>
    ///     Peeking does not lock or settle a message. Reports degraded when no diagnostic target is configured.
    ///     Failures map to unhealthy results. Cancellation requested by the caller propagates.
    /// </remarks>
    public async Task<DiagnosticResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        if (_options.ConnectivityCheckTarget is null)
        {
            return new DiagnosticResult(
                DiagnosticStatus.Degraded,
                "Azure Service Bus connectivity is not configured; set ConnectivityCheckTarget.");
        }

        try
        {
            var receiver = CreateReceiver(_options.ConnectivityCheckTarget);
            await using (receiver.ConfigureAwait(false))
            {
                await receiver.PeekMessagesAsync(1, cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            return new DiagnosticResult(
                DiagnosticStatus.Healthy,
                "Azure Service Bus entity is available.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return CreateUnhealthyResult();
        }
        catch (ServiceBusException)
        {
            return CreateUnhealthyResult();
        }
#pragma warning disable CA1031 // Diagnostic probes must map unexpected failures to unhealthy results without throwing.
        catch (Exception)
#pragma warning restore CA1031
        {
            return CreateUnhealthyResult();
        }
    }

    private ServiceBusReceiver CreateReceiver(AzureServiceBusDiagnosticTarget target)
    {
        return target switch
        {
            AzureServiceBusQueueDiagnosticTarget queue => _client.CreateReceiver(queue.QueueName),
            AzureServiceBusSubscriptionDiagnosticTarget subscription =>
                _client.CreateReceiver(subscription.TopicName, subscription.SubscriptionName),
            _ => throw new ArgumentOutOfRangeException(nameof(target), target, "Unsupported diagnostic target.")
        };
    }

    private static DiagnosticResult CreateUnhealthyResult()
    {
        return new DiagnosticResult(
            DiagnosticStatus.Unhealthy,
            "Azure Service Bus entity is unavailable.");
    }
}
