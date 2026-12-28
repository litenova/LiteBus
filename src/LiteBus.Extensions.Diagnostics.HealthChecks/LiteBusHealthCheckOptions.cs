using LiteBus.Runtime.Abstractions.Diagnostics;

namespace LiteBus.Extensions.Diagnostics.HealthChecks;

/// <summary>
///     Configures manifest probe execution and empty-manifest readiness behavior for <see cref="LiteBusHealthCheck" />.
/// </summary>
public sealed class LiteBusHealthCheckOptions
{
    /// <summary>
    ///     Whether zero registered probes should fail the health check.
    /// </summary>
    /// <value>
    ///     When <see langword="true" />, the check reports degraded when the manifest has no probes. When
    ///     <see langword="false" />, the check reports healthy with no probe data. The default is
    ///     <see langword="true" />, matching <c>GET /litebus/health</c> when
    ///     <c>LiteBusManagementOptions.FailHealthWhenNoProbes</c> is enabled.
    /// </value>
    public bool FailHealthWhenNoProbes { get; set; } = true;

    /// <summary>
    ///     Timeout and parallelism limits applied to manifest diagnostic probes.
    /// </summary>
    /// <value>The run limits. The default allows four concurrent probes at five seconds each.</value>
    public DiagnosticCheckRunOptions DiagnosticChecks { get; set; } = new();
}
