using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions.Diagnostics;
using RabbitMQ.Client.Exceptions;

namespace LiteBus.Transport.Amqp;

/// <summary>
///     Verifies that the configured AMQP broker accepts a connection.
/// </summary>
public sealed class AmqpConnectivityDiagnosticCheck : IDiagnosticCheck
{
    private readonly IAmqpConnectionManager _connectionManager;

    /// <summary>
    ///     Creates a connectivity check using the shared AMQP connection manager.
    /// </summary>
    /// <param name="connectionManager">Connection manager used to open the shared broker connection.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="connectionManager" /> is <see langword="null" />.
    /// </exception>
    public AmqpConnectivityDiagnosticCheck(IAmqpConnectionManager connectionManager)
    {
        ArgumentNullException.ThrowIfNull(connectionManager);
        _connectionManager = connectionManager;
    }

    /// <summary>
    ///     Stable probe name reported to operators.
    /// </summary>
    public string Name => "transport.amqp.connectivity";

    /// <inheritdoc />
    /// <remarks>
    ///     Broker connectivity failures and unexpected failures map to unhealthy results. Cancellation requested by
    ///     the caller propagates.
    /// </remarks>
    public async Task<DiagnosticResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var connection = await _connectionManager.GetConnectionAsync(cancellationToken).ConfigureAwait(false);

            return new DiagnosticResult(
                DiagnosticStatus.Healthy,
                "AMQP broker connection is open.",
                new Dictionary<string, object>
                {
                    ["endpoint"] = connection.Endpoint.ToString(),
                    ["isOpen"] = connection.IsOpen
                });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException exception)
        {
            return CreateUnhealthyResult(exception);
        }
        catch (BrokerUnreachableException exception)
        {
            return CreateUnhealthyResult(exception);
        }
        catch (AlreadyClosedException exception)
        {
            return CreateUnhealthyResult(exception);
        }
#pragma warning disable CA1031 // Diagnostic probes must map unexpected failures to unhealthy results without throwing.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            return CreateUnhealthyResult(exception);
        }
    }

    private static DiagnosticResult CreateUnhealthyResult(Exception exception)
    {
        return new DiagnosticResult(
            DiagnosticStatus.Unhealthy,
            "AMQP broker connection is unavailable.",
            new Dictionary<string, object>
            {
                ["errorType"] = exception.GetType().Name
            });
    }
}
