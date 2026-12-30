using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga;

/// <summary>
///     Normalizes <see cref="SagaCorrelation" /> values for storage keys and SQL parameters.
/// </summary>
internal static class SagaCorrelationKey
{
    internal static SagaStorageKey BuildStorageKey(SagaCorrelation correlation)
    {
        ArgumentNullException.ThrowIfNull(correlation);

        return new SagaStorageKey(
            NormalizeTenantId(correlation.TenantId),
            correlation.SagaDefinitionId,
            correlation.CorrelationId);
    }

    internal static string NormalizeTenantId(string? tenantId)
    {
        return string.IsNullOrWhiteSpace(tenantId) ? string.Empty : tenantId;
    }
}
