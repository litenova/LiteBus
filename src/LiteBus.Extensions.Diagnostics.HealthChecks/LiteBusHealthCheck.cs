using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Runtime.Abstractions.Hosting;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace LiteBus.Extensions.Diagnostics.HealthChecks;

/// <summary>
///     Runs registered <see cref="IDiagnosticCheck" /> probes from <see cref="LiteBusHostManifest" />.
/// </summary>
public sealed class LiteBusHealthCheck : IHealthCheck
{
    private readonly LiteBusHostManifest _manifest;

    private readonly LiteBusHealthCheckOptions _options;

    private readonly IServiceProvider _services;

    /// <summary>
    ///     Creates a health check that runs the diagnostic probes listed in the host manifest.
    /// </summary>
    /// <param name="manifest">The host manifest that lists diagnostic probe descriptors.</param>
    /// <param name="services">The service provider used to resolve probe implementations.</param>
    /// <param name="options">The options controlling probe execution and zero-probe policy.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="manifest" />, <paramref name="services" />, or <paramref name="options" /> is
    ///     <see langword="null" />.
    /// </exception>
    public LiteBusHealthCheck(
        LiteBusHostManifest manifest,
        IServiceProvider services,
        LiteBusHealthCheckOptions options)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        _manifest = manifest;
        _services = services;
        _options = options;
    }

    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var runResult = await DiagnosticCheckRunner.RunAsync(
                _manifest,
                _services,
                _options.FailHealthWhenNoProbes,
                _options.DiagnosticChecks,
                cancellationToken)
            .ConfigureAwait(false);

        return MapHealthCheckResult(runResult);
    }

    private static HealthCheckResult MapHealthCheckResult(DiagnosticCheckRunResult runResult)
    {
        var data = BuildData(runResult.Probes);

        return runResult.Status switch
        {
            DiagnosticAggregateStatus.Healthy when runResult.Probes.Count == 0 =>
                HealthCheckResult.Healthy("No LiteBus diagnostic probes are registered."),
            DiagnosticAggregateStatus.Healthy =>
                HealthCheckResult.Healthy("All LiteBus diagnostic probes succeeded.", data),
            DiagnosticAggregateStatus.Unhealthy =>
                HealthCheckResult.Unhealthy(
                    "One or more LiteBus diagnostic probes reported unhealthy status.",
                    data: data),
            _ => HealthCheckResult.Degraded(
                runResult.Probes is [{ Name: "litebus.probes" }]
                    ? "No LiteBus diagnostic probes are registered."
                    : "One or more LiteBus diagnostic probes reported degraded status.",
                data: data)
        };
    }

    private static Dictionary<string, object> BuildData(IReadOnlyList<DiagnosticProbeOutcome> probes)
    {
        return new Dictionary<string, object>
        {
            ["probes"] = probes.Select(probe => new Dictionary<string, object?>
            {
                ["name"] = probe.Name,
                ["status"] = probe.Status.ToString(),
                ["description"] = probe.Description,
                ["data"] = probe.Data
            }).ToArray()
        };
    }
}
