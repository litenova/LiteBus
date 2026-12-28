namespace LiteBus.Saga.Correlation;

/// <summary>
///     Carries one message business-key registration used by the saga correlation resolver.
/// </summary>
internal sealed record SagaCorrelationRegistration
{
    internal SagaCorrelationRegistration(
        Type messageType,
        string sagaDefinitionId,
        Func<object, string?> keySelector,
        bool canStart,
        Delegate sourceSelector)
    {
        MessageType = messageType;
        SagaDefinitionId = sagaDefinitionId;
        KeySelector = keySelector;
        CanStart = canStart;
        SourceSelector = sourceSelector;
    }

    internal Type MessageType { get; }

    internal string SagaDefinitionId { get; }

    internal Func<object, string?> KeySelector { get; }

    internal bool CanStart { get; }

    internal Delegate SourceSelector { get; }
}
