using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga.Correlation;

/// <summary>
///     Carries the saga correlation resolved from a message business key.
/// </summary>
public sealed record SagaCorrelationResolution
{
    /// <summary>
    ///     Creates a correlation resolution from the business key resolved for one message.
    /// </summary>
    /// <param name="correlation">The saga correlation built from the business key.</param>
    /// <param name="canStart">Whether the message may create the saga instance when no row exists.</param>
    public SagaCorrelationResolution(SagaCorrelation correlation, bool canStart)
    {
        Correlation = correlation;
        CanStart = canStart;
    }

    /// <summary>
    ///     The saga correlation built from the business key.
    /// </summary>
    public SagaCorrelation Correlation { get; }

    /// <summary>
    ///     <see langword="true" /> when the message may create the saga instance when no row exists.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> for a message registered through <c>StartsWith</c>; <see langword="false" />
    ///     for a message registered through <c>ContinuesWith</c>, which is skipped when no instance exists.
    /// </value>
    public bool CanStart { get; }
}
