using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Amazon.SQS;
using Amazon.SQS.Model;
using LiteBus.Runtime.Abstractions.Diagnostics;

namespace LiteBus.Transport.AwsSqs;

/// <summary>
///     Verifies that the configured SQS client can read one target queue using least-privilege queue permissions.
/// </summary>
public sealed class AwsSqsConnectivityDiagnosticCheck : IDiagnosticCheck
{
    private readonly IAmazonSQS _client;

    private readonly AwsSqsTransportOptions _options;

    /// <summary>
    ///     Creates an SQS connectivity check from the client and transport options.
    /// </summary>
    /// <param name="client">SQS client used to read queue attributes.</param>
    /// <param name="options">Transport options containing the connectivity check queue URL.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="client" /> or <paramref name="options" /> is <see langword="null" />.
    /// </exception>
    public AwsSqsConnectivityDiagnosticCheck(IAmazonSQS client, AwsSqsTransportOptions options)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);
        _client = client;
        _options = options;
    }

    /// <inheritdoc />
    public string Name => "transport.sqs.connectivity";

    /// <inheritdoc />
    /// <remarks>
    ///     Reports degraded when <c>ConnectivityCheckQueueUrl</c> is not configured. Failures map to unhealthy
    ///     results. Cancellation requested by the caller propagates.
    /// </remarks>
    public async Task<DiagnosticResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.ConnectivityCheckQueueUrl))
        {
            return new DiagnosticResult(
                DiagnosticStatus.Degraded,
                "SQS connectivity is not configured; set ConnectivityCheckQueueUrl.");
        }

        try
        {
            var response = await _client.GetQueueAttributesAsync(
                    new GetQueueAttributesRequest
                    {
                        QueueUrl = _options.ConnectivityCheckQueueUrl,
                        AttributeNames = [QueueAttributeName.QueueArn]
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            return response.HttpStatusCode == HttpStatusCode.OK && !string.IsNullOrWhiteSpace(response.QueueARN)
                ? new DiagnosticResult(DiagnosticStatus.Healthy, "SQS queue attributes are available.")
                : CreateUnhealthyResult();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return CreateUnhealthyResult();
        }
        catch (AmazonSQSException)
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

    private static DiagnosticResult CreateUnhealthyResult()
    {
        return new DiagnosticResult(
            DiagnosticStatus.Unhealthy,
            "SQS queue attributes are unavailable.");
    }
}
