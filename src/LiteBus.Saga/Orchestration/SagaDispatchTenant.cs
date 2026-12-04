using LiteBus.Messaging.Abstractions;
using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga.Orchestration;

/// <summary>
///     Reads the tenant an orchestrator dispatch handler runs under from the same source the saga processor hook uses.
/// </summary>
/// <remarks>
///     When a durable envelope is being processed, the hook already stored its tenant on the ambient saga correlation,
///     so the handler reads that correlation first. When the trigger arrives without an envelope, through the event
///     mediator, the handler falls back to the ambient execution identity the envelope factory would have stamped.
///     Both read the same tenant, so no second channel exists.
/// </remarks>
internal static class SagaDispatchTenant
{
    /// <summary>
    ///     Resolves the tenant identifier for one orchestrator dispatch.
    /// </summary>
    /// <param name="sagaContext">The ambient saga context the processor hook attaches during durable dispatch.</param>
    /// <returns>The tenant on the processed envelope, the ambient identity tenant, or <see langword="null" /> when unscoped.</returns>
    internal static string? Resolve(ISagaContext sagaContext)
    {
        ArgumentNullException.ThrowIfNull(sagaContext);

        var correlated = sagaContext.Correlation?.TenantId;

        if (!string.IsNullOrWhiteSpace(correlated))
        {
            return correlated;
        }

        return AmbientExecutionContext.GetCurrentOrDefault()?.Identity.TenantId;
    }
}
