namespace LiteBus.Saga;

/// <summary>
///     Identifies one saga row without delimiter-based composite key collisions.
/// </summary>
internal readonly record struct SagaStorageKey
{
    internal SagaStorageKey(string tenantId, string sagaDefinitionId, string correlationId)
    {
        TenantId = tenantId;
        SagaDefinitionId = sagaDefinitionId;
        CorrelationId = correlationId;
    }

    internal string TenantId { get; }

    internal string SagaDefinitionId { get; }

    internal string CorrelationId { get; }
}
