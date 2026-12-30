using System;
using Microsoft.AspNetCore.Mvc;

namespace LiteBus.Extensions.AspNetCore;

/// <summary>
///     Enricher that leaves every problem response unchanged.
/// </summary>
public sealed class NullProblemDetailsEnricher : IProblemDetailsEnricher
{
    /// <summary>
    ///     Creates an enricher that leaves every problem response unchanged.
    /// </summary>
    public NullProblemDetailsEnricher()
    {
    }

    /// <summary>
    ///     Shared enricher used unless the application configures another one.
    /// </summary>
    public static NullProblemDetailsEnricher Default { get; } = new();

    /// <inheritdoc />
    public void Enrich(ProblemDetails problem, ProblemDetailsEnrichmentContext context)
    {
        ArgumentNullException.ThrowIfNull(problem);
        ArgumentNullException.ThrowIfNull(context);
    }
}
