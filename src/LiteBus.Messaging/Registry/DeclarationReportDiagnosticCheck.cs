using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;

namespace LiteBus.Messaging.Registry;

/// <summary>
///     Lists the messages that state no position on a report-mode declaration requirement.
/// </summary>
/// <remarks>
///     Reports degraded with every message still missing a position, so a team adopts declarations message by
///     message; reports healthy when nothing is missing. Every resolution happens inside a dispatch scope.
/// </remarks>
public sealed class DeclarationReportDiagnosticCheck : IDiagnosticCheck
{
    /// <summary>
    ///     Probe name reported in diagnostic results.
    /// </summary>
    public const string CheckName = "litebus.declarations";

    private readonly IServiceProvider _serviceProvider;

    /// <summary>
    ///     Creates a probe listing messages with no position on a report-mode declaration requirement.
    /// </summary>
    /// <param name="serviceProvider">Provider used to look for the catalog and the declaration report.</param>
    /// <exception cref="ArgumentNullException"><paramref name="serviceProvider" /> is <see langword="null" />.</exception>
    public DeclarationReportDiagnosticCheck(IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        _serviceProvider = serviceProvider;
    }

    /// <inheritdoc />
    public string Name => CheckName;

    /// <inheritdoc />
    /// <remarks>
    ///     The result data carries the per-message declaration source table under <c>sources</c>: each registered
    ///     message, each effective declaration value type it holds, and the source that supplied it. The table is
    ///     present on healthy and degraded results; the unhealthy branch reports which registration is missing
    ///     instead.
    /// </remarks>
    public Task<DiagnosticResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        var catalog = Resolve<IMessageCatalog>();
        var report = Resolve<DeclarationReport>();
        var model = Resolve<ICompositionModel>();

        if (catalog is null || report is null || model is null)
        {
            return Task.FromResult(new DiagnosticResult(
                DiagnosticStatus.Unhealthy,
                "The declaration report cannot be evaluated because "
                + MissingRegistration(catalog, report, model)
                + " Register the probe through a report-mode RequireDeclaration rather than by hand.",
                new Dictionary<string, object>
                {
                    ["component"] = "declarations",
                    ["catalogRegistered"] = catalog is not null,
                    ["reportRegistered"] = report is not null,
                    ["modelRegistered"] = model is not null
                }));
        }

        Dictionary<DeclarationRequirement, List<string>> undeclared = [];

        foreach (var requirement in report.Requirements)
        {
            var missing = catalog
                .MissingDeclaration(requirement.ValueType, requirement.Scope)
                .Select(entry => entry.MessageType.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList();

            if (missing.Count > 0)
            {
                undeclared[requirement] = missing;
            }
        }

        var sources = SourceTable(model);

        if (undeclared.Count == 0)
        {
            return Task.FromResult(new DiagnosticResult(
                DiagnosticStatus.Healthy,
                "Every registered message states a position on every reported declaration.",
                new Dictionary<string, object>
                {
                    ["component"] = "declarations",
                    ["undeclaredCount"] = 0,
                    ["sources"] = sources
                }));
        }

        var names = undeclared
            .SelectMany(pair => pair.Value)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        var lines = undeclared
            .OrderBy(pair => pair.Key.ValueType.Name, StringComparer.Ordinal)
            .Select(pair =>
                $"  {pair.Key.ValueType.Name} ({pair.Key.ScopeDescription}) is not declared by: "
                + string.Join(", ", pair.Value));

        var count = names.Count;
        var header = count == 1
            ? "One registered message states no position on a reported declaration:"
            : $"{count} registered messages state no position on a reported declaration:";

        return Task.FromResult(new DiagnosticResult(
            DiagnosticStatus.Degraded,
            header
            + Environment.NewLine + string.Join(Environment.NewLine, lines)
            + Environment.NewLine
            + "Declare the value with an attribute or a definition class, or record why the message does not need it "
            + "with [DeclarationExempt(typeof(TValue), \"rationale\")]. Narrow the requirement instead if the "
            + "messages listed were never meant to be in its scope.",
            new Dictionary<string, object>
            {
                ["component"] = "declarations",
                ["undeclaredCount"] = count,
                ["undeclared"] = names.ToArray(),
                ["sources"] = sources
            }));
    }

    private static string MissingRegistration(
        IMessageCatalog? catalog,
        DeclarationReport? report,
        ICompositionModel? model)
    {
        if (catalog is null)
        {
            return "no IMessageCatalog is registered.";
        }

        if (report is null)
        {
            return "no declaration report is registered.";
        }

        return "no composition model is registered.";
    }

    /// <summary>
    ///     Builds the per-message declaration source table from the composition model.
    /// </summary>
    /// <param name="model">Everything the host composed.</param>
    /// <returns>Each registered message, each declaration value type it holds, and its source.</returns>
    /// <remarks>
    ///     <para>
    ///         Every catalog message appears, including one that declares nothing, so a bare message reads as an
    ///         empty table rather than as a message the probe never saw.
    ///     </para>
    ///     <para>
    ///         Keys are full type names: two modules may register messages or declare values under one simple
    ///         name, and collapsing them under it would hide a declaration.
    ///     </para>
    /// </remarks>
    private static SortedDictionary<string, SortedDictionary<string, string>> SourceTable(ICompositionModel model)
    {
        SortedDictionary<string, SortedDictionary<string, string>> table = new(StringComparer.Ordinal);

        foreach (var entry in model.Messages)
        {
            SortedDictionary<string, string> sources = new(StringComparer.Ordinal);

            foreach (var record in model.DeclarationsFor(entry.MessageType))
            {
                var valueType = record.DeclarationType.FullName ?? record.DeclarationType.Name;
                sources[valueType] = record.Source.ToString();
            }

            table[entry.MessageType.FullName ?? entry.MessageType.Name] = sources;
        }

        return table;
    }

    /// <summary>
    ///     Resolves a service from a dispatch scope, falling back to the provider the probe was given.
    /// </summary>
    /// <typeparam name="TService">The service type to resolve.</typeparam>
    /// <returns>The registered service, or <see langword="null" /> when none is registered.</returns>
    /// <remarks>
    ///     Resolving from a dispatch scope keeps the probe consistent with the other probes under a container that
    ///     validates scopes, even though both services looked up here are singletons.
    /// </remarks>
    private TService? Resolve<TService>()
        where TService : class
    {
        if (_serviceProvider.GetService(typeof(IMessageDispatchScopeFactory)) is not IMessageDispatchScopeFactory factory)
        {
            return _serviceProvider.GetService(typeof(TService)) as TService;
        }

        using var scope = factory.CreateScope();
        return scope.ServiceProvider.GetService(typeof(TService)) as TService;
    }
}
