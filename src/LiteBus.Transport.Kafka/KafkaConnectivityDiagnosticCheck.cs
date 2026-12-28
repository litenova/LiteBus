using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using LiteBus.Runtime.Abstractions.Diagnostics;

namespace LiteBus.Transport.Kafka;

/// <summary>
///     Verifies that the configured Kafka cluster returns its description within a bounded interval.
/// </summary>
public sealed class KafkaConnectivityDiagnosticCheck : IDiagnosticCheck
{
    private readonly IAdminClient _adminClient;

    private readonly KafkaTransportOptions _options;

    /// <summary>
    ///     Creates a Kafka connectivity diagnostic check from an admin client and transport settings.
    /// </summary>
    /// <param name="adminClient">Admin client used for the cluster description request.</param>
    /// <param name="options">Transport settings supplying the diagnostic request timeout.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="adminClient" /> or <paramref name="options" /> is <see langword="null" />.
    /// </exception>
    public KafkaConnectivityDiagnosticCheck(IAdminClient adminClient, KafkaTransportOptions options)
    {
        ArgumentNullException.ThrowIfNull(adminClient);
        ArgumentNullException.ThrowIfNull(options);
        _adminClient = adminClient;
        _options = options;
    }

    /// <inheritdoc />
    public string Name => "transport.kafka.connectivity";

    /// <inheritdoc />
    /// <remarks>
    ///     Returns healthy only when the cluster description lists at least one broker. SDK failures and request
    ///     timeouts return an unhealthy result instead of throwing. Cancellation requested through
    ///     <paramref name="cancellationToken" /> propagates to the caller.
    /// </remarks>
    public async Task<DiagnosticResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await _adminClient.DescribeClusterAsync(new DescribeClusterOptions
            {
                RequestTimeout = _options.ConnectivityCheckTimeout
            })
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);

            return result.Nodes.Count > 0
                ? new DiagnosticResult(
                    DiagnosticStatus.Healthy,
                    "Kafka cluster description is available.",
                    new Dictionary<string, object> { ["brokerCount"] = result.Nodes.Count })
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
        catch (KafkaException)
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
            "Kafka cluster description is unavailable.");
    }
}
