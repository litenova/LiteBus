using System;
using LiteBus.Auditing.Abstractions;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Auditing.Engine;
using LiteBus.Runtime.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiteBus.Auditing.Linking;

/// <summary>
///     Links the staged audit records a crash left unlinked, on the sweep interval.
/// </summary>
/// <remarks>
///     <para>
///         The <see cref="LiteBus.Auditing.Abstractions.AuditLink.AfterCommit" /> path links inline
///         right after commit; this loop covers what a crash interrupted by sweeping every
///         <see cref="AuditLinkSweepHostOptions.Interval" /> for records staged longer ago than
///         <see cref="AuditLinkSweepHostOptions.OlderThan" />. A sweep that fails is logged with its
///         exception and retried on the next interval, so a store outage never loses staged records
///         silently.
///     </para>
/// </remarks>
internal sealed class AuditLinkSweepBackgroundService : IBackgroundService
{
    private readonly IAuditLinker _linker;

    private readonly AuditLinkSweepHostOptions _hostOptions;

    private readonly TimeProvider _timeProvider;

    private readonly ILogger<AuditLinkSweepBackgroundService> _logger;

    public AuditLinkSweepBackgroundService(
        IAuditLinker linker,
        AuditLinkSweepHostOptions hostOptions,
        TimeProvider? timeProvider = null,
        ILogger<AuditLinkSweepBackgroundService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(linker);
        ArgumentNullException.ThrowIfNull(hostOptions);

        _linker = linker;
        _hostOptions = hostOptions;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<AuditLinkSweepBackgroundService>.Instance;
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _hostOptions.Validate();

        if (!_hostOptions.Enabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _linker.SweepAsync(_hostOptions.OlderThan, stoppingToken).ConfigureAwait(false);
                await Task.Delay(_hostOptions.Interval, _timeProvider, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
#pragma warning disable CA1031 // The sweep must survive any store failure and retry on the next interval.
            catch (Exception exception)
            {
                AuditLinkSweepLogMessages.SweepFailed(_logger, exception, _hostOptions.Interval);

                try
                {
                    await Task.Delay(_hostOptions.Interval, _timeProvider, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
#pragma warning restore CA1031
        }
    }
}
