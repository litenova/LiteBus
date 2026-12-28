using System;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Storage.Blobs;
using LiteBus.Runtime.Abstractions.Diagnostics;
using Microsoft.Extensions.Logging;

namespace LiteBus.Auditing.Anchors.AzureBlob;

/// <summary>
///     Verifies Azure Blob Storage anchor reachability by reading the checkpoint container.
/// </summary>
public sealed class AzureBlobCheckpointAnchorDiagnosticCheck : IDiagnosticCheck
{
    /// <summary>
    ///     Stable probe name reported to operators and health hosts.
    /// </summary>
    public const string ProbeName = "auditing.anchor.azure_blob.connectivity";

    private static readonly Action<ILogger, string, Exception?> ContainerUnavailableMessage =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(2801, "ContainerUnavailable"),
            "The Azure Blob checkpoint container '{ContainerName}' is unavailable.");

    private readonly BlobServiceClient _client;

    private readonly AzureBlobCheckpointAnchorOptions _options;

    private readonly ILogger<AzureBlobCheckpointAnchorDiagnosticCheck>? _logger;

    /// <summary>
    ///     Creates a diagnostic check that verifies Azure Blob Storage anchor reachability by reading the checkpoint container.
    /// </summary>
    /// <param name="client">The shared blob service client used to read the checkpoint container.</param>
    /// <param name="options">The anchor settings naming the checkpoint container.</param>
    /// <param name="logger">The logger SDK failures are written to, or <see langword="null" /> for none.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="client" /> or <paramref name="options" /> is <see langword="null" />.
    /// </exception>
    public AzureBlobCheckpointAnchorDiagnosticCheck(
        BlobServiceClient client,
        AzureBlobCheckpointAnchorOptions options,
        ILogger<AzureBlobCheckpointAnchorDiagnosticCheck>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);
        _client = client;
        _options = options;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => ProbeName;

    /// <inheritdoc />
    /// <remarks>
    ///     Reading the container changes nothing. A container that does not exist yet is degraded rather than
    ///     unhealthy, because the publisher creates it with the first checkpoint. The final
    ///     <see cref="Exception" /> handler prevents an adapter diagnostic from escaping into sibling probes.
    /// </remarks>
    public async Task<DiagnosticResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var container = _client.GetBlobContainerClient(_options.ContainerName);
            var exists = await container.ExistsAsync(cancellationToken).ConfigureAwait(false);

            return exists.Value
                ? new DiagnosticResult(
                    DiagnosticStatus.Healthy,
                    "The Azure Blob checkpoint container is available.")
                : new DiagnosticResult(
                    DiagnosticStatus.Degraded,
                    "The Azure Blob checkpoint container does not exist yet; it is created with the first published checkpoint.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException exception)
        {
            LogUnavailable(exception);

            return CreateUnhealthyResult();
        }
        catch (RequestFailedException exception)
        {
            LogUnavailable(exception);

            return CreateUnhealthyResult();
        }
#pragma warning disable CA1031 // Diagnostic probes must map unexpected failures to unhealthy results without throwing.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            LogUnavailable(exception);

            return CreateUnhealthyResult();
        }
    }

    private void LogUnavailable(Exception exception)
    {
        if (_logger is not null)
        {
            ContainerUnavailableMessage(_logger, _options.ContainerName, exception);
        }
    }

    private static DiagnosticResult CreateUnhealthyResult()
    {
        return new DiagnosticResult(
            DiagnosticStatus.Unhealthy,
            "The Azure Blob checkpoint container is unavailable.");
    }
}
