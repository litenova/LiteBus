using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga.Correlation;

/// <summary>
///     Resolves the saga correlation for one durable message from business-key registrations.
/// </summary>
/// <remarks>
///     The hook consults this resolver before falling back to the envelope correlation identifier, so a stable
///     business key from the message body identifies the saga instance while the envelope correlation keeps
///     carrying distributed trace correlation across requests, retries, and jobs. The saga module registers the
///     configured resolver for dependency injection next to the state type registry.
/// </remarks>
public interface ISagaCorrelationResolver
{
    /// <summary>
    ///     Determines whether one message type has a business-key registration.
    /// </summary>
    /// <param name="messageType">The CLR message type to look up.</param>
    /// <returns>
    ///     <see langword="true" /> when the type was registered through <c>StartsWith</c> or <c>ContinuesWith</c>;
    ///     otherwise, <see langword="false" />.
    /// </returns>
    bool HasRegistration(Type messageType);

    /// <summary>
    ///     Resolves the saga correlation for one message from its registered business-key selector.
    /// </summary>
    /// <param name="message">The deserialized message instance.</param>
    /// <param name="tenantId">The optional tenant identifier from the processor envelope.</param>
    /// <param name="resolution">The resolved correlation and start permission when a key was extracted.</param>
    /// <returns>
    ///     <see langword="true" /> when a registration matched and its selector returned a non-blank business key;
    ///     otherwise, <see langword="false" />. A blank selector result is not a correlation, so the caller leaves
    ///     the saga scope inactive instead of falling back to the envelope correlation.
    /// </returns>
    bool TryResolve(object message, string? tenantId, out SagaCorrelationResolution? resolution);
}
