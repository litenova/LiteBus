using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions.Tenancy;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;

namespace LiteBus.Messaging.Tenancy;

/// <summary>
///     Reports whether tenant metadata comes from the default provider or an application one, for an application that
///     enabled tenancy.
/// </summary>
/// <remarks>
///     Enabling tenancy registers the default <see cref="ITenantMetadataProvider" />, which answers every tenant with
///     unknown metadata: no time zone, culture, or attributes, and schedules read occurrences in UTC. The probe reports
///     degraded while the default provider answers, so an application registers its own provider over tenant records.
///     Every resolution happens inside a dispatch scope.
/// </remarks>
public sealed class TenantMetadataDiagnosticCheck : IDiagnosticCheck
{
    /// <summary>
    ///     Probe name reported in diagnostic results.
    /// </summary>
    public const string CheckName = "litebus.tenancy.metadata";

    private readonly IServiceProvider _serviceProvider;

    /// <summary>
    ///     Creates a probe reporting whether tenant metadata comes from the default provider.
    /// </summary>
    /// <param name="serviceProvider">Provider used to look for a registered tenant metadata provider.</param>
    /// <exception cref="ArgumentNullException"><paramref name="serviceProvider" /> is <see langword="null" />.</exception>
    public TenantMetadataDiagnosticCheck(IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        _serviceProvider = serviceProvider;
    }

    /// <inheritdoc />
    public string Name => CheckName;

    /// <inheritdoc />
    public Task<DiagnosticResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        var provider = Resolve();

        if (provider is null)
        {
            return Task.FromResult(new DiagnosticResult(
                DiagnosticStatus.Unhealthy,
                "The tenancy metadata probe cannot be evaluated because no ITenantMetadataProvider is registered. "
                + "Register the probe through UseTenancy rather than by hand.",
                new Dictionary<string, object>
                {
                    ["component"] = "tenancy",
                    ["providerRegistered"] = false
                }));
        }

        if (provider is DefaultTenantMetadataProvider)
        {
            return Task.FromResult(new DiagnosticResult(
                DiagnosticStatus.Degraded,
                "Tenancy is enabled and tenant metadata resolves through the default provider, so every tenant "
                + "answers unknown: no time zone, no culture, and no attributes. Schedules read occurrences in UTC. "
                + "Implement ITenantMetadataProvider over the application tenant records to resolve per-tenant metadata.",
                new Dictionary<string, object>
                {
                    ["component"] = "tenancy",
                    ["providerRegistered"] = true,
                    ["isDefault"] = true,
                    ["providerType"] = provider.GetType().FullName ?? provider.GetType().Name
                }));
        }

        return Task.FromResult(new DiagnosticResult(
            DiagnosticStatus.Healthy,
            $"Tenancy is enabled and tenant metadata resolves through '{provider.GetType().Name}'.",
            new Dictionary<string, object>
            {
                ["component"] = "tenancy",
                ["providerRegistered"] = true,
                ["isDefault"] = false,
                ["providerType"] = provider.GetType().FullName ?? provider.GetType().Name
            }));
    }

    /// <summary>
    ///     Resolves the tenant metadata provider from a dispatch scope, falling back to the provider the probe was
    ///     given.
    /// </summary>
    /// <returns>The registered provider, or <see langword="null" /> when none is registered.</returns>
    /// <remarks>
    ///     Resolving from a dispatch scope keeps the probe consistent with the other probes under a container that
    ///     validates scopes, even though the provider looked up here is a singleton.
    /// </remarks>
    private ITenantMetadataProvider? Resolve()
    {
        if (_serviceProvider.GetService(typeof(IMessageDispatchScopeFactory)) is not IMessageDispatchScopeFactory factory)
        {
            return _serviceProvider.GetService(typeof(ITenantMetadataProvider)) as ITenantMetadataProvider;
        }

        using var scope = factory.CreateScope();
        return scope.ServiceProvider.GetService(typeof(ITenantMetadataProvider)) as ITenantMetadataProvider;
    }
}
