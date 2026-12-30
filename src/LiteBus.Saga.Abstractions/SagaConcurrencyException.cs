namespace LiteBus.Saga.Abstractions;

/// <summary>
///     Raised when optimistic saga persistence detects a concurrent update.
/// </summary>
public sealed class SagaConcurrencyException : Exception
{
    /// <summary>
    ///     Creates an exception for the correlation whose save failed due to a version conflict.
    /// </summary>
    /// <param name="correlation">The correlation whose save failed due to a version conflict.</param>
    public SagaConcurrencyException(SagaCorrelation correlation)
        : base($"Saga '{correlation.SagaDefinitionId}' with correlation '{correlation.CorrelationId}' was updated concurrently.")
    {
        Correlation = correlation;
    }

    /// <summary>
    ///     The saga correlation whose save failed due to a version conflict.
    /// </summary>
    public SagaCorrelation Correlation { get; }
}
