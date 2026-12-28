using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga.Extensions.OpenTelemetry;

/// <summary>
///     Reports saga instances that have been held or running longer than the configured age, so operators find
///     stuck orchestrations before their wakeups or retries land.
/// </summary>
/// <remarks>
///     The probe only reads through <see cref="ISagaStore.QueryAsync" />, so it stays store-neutral and works with
///     every saga store. Each scan reads the oldest-updated rows first and reports <c>truncated</c> when a scan
///     filled its row limit, so operators can tell a complete scan from a bounded one. A store failure is not caught
///     here: the diagnostic runner isolates a failing probe and reports it as unhealthy without affecting sibling
///     probes.
/// </remarks>
public sealed class SagaStuckInstancesDiagnosticCheck : IDiagnosticCheck
{
    /// <summary>
    ///     Stable probe name reported to operators and health hosts.
    /// </summary>
    public const string CheckName = "saga.stuck";

    private const int MaxReportedInstances = 10;

    private readonly IServiceProvider _serviceProvider;

    /// <summary>
    ///     Creates a stuck-instance probe that resolves the saga store and options from <paramref name="serviceProvider" />.
    /// </summary>
    /// <param name="serviceProvider">
    ///     The provider that supplies the saga store, the stuck-instances options, and the clock.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="serviceProvider" /> is <see langword="null" />.</exception>
    public SagaStuckInstancesDiagnosticCheck(IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        _serviceProvider = serviceProvider;
    }

    /// <inheritdoc />
    public string Name => CheckName;

    /// <inheritdoc />
    public async Task<DiagnosticResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        var (store, scope) = ResolveStore();

        try
        {
            return await CheckWithStoreAsync(store, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (scope is not null)
            {
                await scope.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task<DiagnosticResult> CheckWithStoreAsync(ISagaStore? store, CancellationToken cancellationToken)
    {
        if (store is null)
        {
            return new DiagnosticResult(
                DiagnosticStatus.Unhealthy,
                "Saga stuck-instance detection is enabled but no ISagaStore is registered, so held and running "
                + "instances cannot be inspected. Register a saga storage implementation with the application container.",
                new Dictionary<string, object>
                {
                    ["component"] = "saga",
                    ["storeRegistered"] = false
                });
        }

        var options = ResolveOptions();
        var now = ResolveClock().GetUtcNow();

        var held = await store.QueryAsync(
                new SagaQueryFilter { Status = SagaStatus.Held, Take = options.Take, SortOrder = SagaQuerySortOrder.OldestFirst },
                cancellationToken)
            .ConfigureAwait(false);
        var running = await store.QueryAsync(
                new SagaQueryFilter { Status = SagaStatus.Running, Take = options.Take, SortOrder = SagaQuerySortOrder.OldestFirst },
                cancellationToken)
            .ConfigureAwait(false);

        var stuckHeld = FindStuck(held, options.HeldAge, now);
        var stuckRunning = FindStuck(running, options.RunningAge, now);

        var data = new Dictionary<string, object>
        {
            ["component"] = "saga",
            ["storeRegistered"] = true,
            ["heldScanned"] = held.Count,
            ["runningScanned"] = running.Count,
            ["stuckHeld"] = stuckHeld.Count,
            ["stuckRunning"] = stuckRunning.Count,
            ["truncated"] = held.Count >= options.Take || running.Count >= options.Take,
            ["heldTruncated"] = held.Count >= options.Take,
            ["runningTruncated"] = running.Count >= options.Take,
            ["heldAgeSeconds"] = options.HeldAge.TotalSeconds,
            ["runningAgeSeconds"] = options.RunningAge.TotalSeconds,
            ["oldestHeldAgeSeconds"] = OldestAgeSeconds(stuckHeld, now),
            ["oldestRunningAgeSeconds"] = OldestAgeSeconds(stuckRunning, now),
            ["heldInstances"] = DescribeInstances(stuckHeld),
            ["runningInstances"] = DescribeInstances(stuckRunning)
        };

        if (stuckHeld.Count > 0 || stuckRunning.Count > 0)
        {
            return new DiagnosticResult(
                DiagnosticStatus.Degraded,
                "Saga instances have been held or running longer than the configured age.",
                data);
        }

        return new DiagnosticResult(
            DiagnosticStatus.Healthy,
            "No saga instance has been held or running longer than the configured age.",
            data);
    }

    /// <summary>
    ///     Resolves the saga store from a dispatch scope, falling back to the provider the probe was given.
    /// </summary>
    /// <returns>
    ///     The registered store and the dispatch scope opened for it, or <see langword="null" /> for the store when
    ///     none is registered. The caller owns the scope and disposes it after the scan.
    /// </returns>
    /// <remarks>
    ///     A store wrapping a database session is scoped, and resolving a scoped service from a root provider is an
    ///     error in a container validating scopes, so the lookup goes through a dispatch scope where one is available.
    ///     The scope stays open for the queries: disposing it at resolution would dispose the scoped session the
    ///     store wraps before the first query runs.
    /// </remarks>
    private (ISagaStore? Store, IMessageDispatchScope? Scope) ResolveStore()
    {
        if (_serviceProvider.GetService(typeof(IMessageDispatchScopeFactory)) is not IMessageDispatchScopeFactory factory)
        {
            return (_serviceProvider.GetService(typeof(ISagaStore)) as ISagaStore, null);
        }

        var scope = factory.CreateScope();
        return (scope.ServiceProvider.GetService(typeof(ISagaStore)) as ISagaStore, scope);
    }

    private SagaStuckInstancesOptions ResolveOptions()
    {
        return _serviceProvider.GetService(typeof(SagaStuckInstancesOptions)) as SagaStuckInstancesOptions
            ?? new SagaStuckInstancesOptions();
    }

    private TimeProvider ResolveClock()
    {
        return _serviceProvider.GetService(typeof(TimeProvider)) as TimeProvider ?? TimeProvider.System;
    }

    private static List<SagaInstanceSummary> FindStuck(
        IReadOnlyList<SagaInstanceSummary> summaries,
        TimeSpan maxAge,
        DateTimeOffset now)
    {
        var stuck = new List<SagaInstanceSummary>();

        foreach (var summary in summaries)
        {
            var updatedAt = summary.UpdatedAt ?? summary.CreatedAt;

            if (updatedAt is not { } timestamp)
            {
                continue;
            }

            if (now - timestamp > maxAge)
            {
                stuck.Add(summary);
            }
        }

        return stuck;
    }

    private static double OldestAgeSeconds(IReadOnlyList<SagaInstanceSummary> stuck, DateTimeOffset now)
    {
        var oldest = 0.0;

        foreach (var summary in stuck)
        {
            var updatedAt = summary.UpdatedAt ?? summary.CreatedAt;

            if (updatedAt is not { } timestamp)
            {
                continue;
            }

            var ageSeconds = (now - timestamp).TotalSeconds;

            if (ageSeconds > oldest)
            {
                oldest = ageSeconds;
            }
        }

        return oldest;
    }

    private static string[] DescribeInstances(IReadOnlyList<SagaInstanceSummary> stuck)
    {
        var described = new List<string>();

        foreach (var summary in stuck)
        {
            if (described.Count >= MaxReportedInstances)
            {
                break;
            }

            described.Add(
                $"{summary.Correlation.SagaDefinitionId}/{summary.Correlation.CorrelationId}");
        }

        return [.. described];
    }
}
