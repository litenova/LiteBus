namespace LiteBus.Saga.Correlation;

/// <summary>
///     Carries one message business-key registration used by the saga correlation resolver.
/// </summary>
internal sealed record SagaCorrelationRegistration
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="SagaCorrelationRegistration" /> class.
    /// </summary>
    /// <param name="messageType">The CLR message type the registration applies to.</param>
    /// <param name="sagaDefinitionId">The saga definition identifier that owns the instance.</param>
    /// <param name="keySelector">The untyped selector that extracts the business key from a message.</param>
    /// <param name="canStart">Whether the message may create the saga instance when no row exists.</param>
    /// <param name="sourceSelector">The original selector passed by the caller, used for repeat detection.</param>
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

    /// <summary>
    ///     Gets the CLR message type the registration applies to.
    /// </summary>
    internal Type MessageType { get; }

    /// <summary>
    ///     Gets the saga definition identifier that owns the instance.
    /// </summary>
    internal string SagaDefinitionId { get; }

    /// <summary>
    ///     Gets the untyped selector that extracts the business key from a message.
    /// </summary>
    internal Func<object, string?> KeySelector { get; }

    /// <summary>
    ///     Gets a value indicating whether the message may create the saga instance when no row exists.
    /// </summary>
    internal bool CanStart { get; }

    /// <summary>
    ///     Gets the original selector passed by the caller, used for repeat detection.
    /// </summary>
    internal Delegate SourceSelector { get; }
}
