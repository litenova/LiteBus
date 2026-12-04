using System.Collections.Generic;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga.Correlation;

/// <summary>
///     Stores message business-key registrations for the saga correlation resolver.
/// </summary>
/// <remarks>
///     Registrations follow one conflict rule: an identical repeat is a no-op, while a conflicting repeat fails
///     composition and names both sources. Two registrations conflict when they name different saga definitions for
///     one message type, or when one message type is registered both as a starter and as a continuer, because the
///     hook could not decide whether the message may create the instance.
/// </remarks>
internal sealed class SagaCorrelationRegistry : ISagaCorrelationResolver
{
    /// <summary>
    ///     The business-key registrations keyed by exact CLR message type.
    /// </summary>
    private readonly Dictionary<Type, SagaCorrelationRegistration> _registrations = new();

    /// <summary>
    ///     Registers a message type whose business key may create the saga instance.
    /// </summary>
    /// <param name="messageType">The CLR message type the registration applies to.</param>
    /// <param name="sagaDefinitionId">The saga definition identifier that owns the instance.</param>
    /// <param name="keySelector">The untyped selector that extracts the business key from a message.</param>
    /// <param name="sourceSelector">The original selector passed by the caller, used for repeat detection.</param>
    /// <exception cref="DurableStorageConfigurationException">
    ///     A conflicting registration already exists for <paramref name="messageType" />.
    /// </exception>
    internal void RegisterStarter(
        Type messageType,
        string sagaDefinitionId,
        Func<object, string?> keySelector,
        Delegate sourceSelector)
    {
        ArgumentNullException.ThrowIfNull(messageType);
        ArgumentException.ThrowIfNullOrWhiteSpace(sagaDefinitionId);
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(sourceSelector);

        Register(messageType, sagaDefinitionId, keySelector, canStart: true, sourceSelector);
    }

    /// <summary>
    ///     Registers a message type whose business key applies only to an existing saga instance.
    /// </summary>
    /// <param name="messageType">The CLR message type the registration applies to.</param>
    /// <param name="sagaDefinitionId">The saga definition identifier that owns the instance.</param>
    /// <param name="keySelector">The untyped selector that extracts the business key from a message.</param>
    /// <param name="sourceSelector">The original selector passed by the caller, used for repeat detection.</param>
    /// <exception cref="DurableStorageConfigurationException">
    ///     A conflicting registration already exists for <paramref name="messageType" />.
    /// </exception>
    internal void RegisterContinuer(
        Type messageType,
        string sagaDefinitionId,
        Func<object, string?> keySelector,
        Delegate sourceSelector)
    {
        ArgumentNullException.ThrowIfNull(messageType);
        ArgumentException.ThrowIfNullOrWhiteSpace(sagaDefinitionId);
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(sourceSelector);

        Register(messageType, sagaDefinitionId, keySelector, canStart: false, sourceSelector);
    }

    /// <summary>
    ///     Gets a value indicating whether a message business-key registration exists.
    /// </summary>
    /// <value><see langword="true" /> when a starter or continuer was registered.</value>
    internal bool HasRegistrations => _registrations.Count > 0;

    /// <inheritdoc />
    public bool HasRegistration(Type messageType)
    {
        ArgumentNullException.ThrowIfNull(messageType);

        return _registrations.ContainsKey(messageType);
    }

    /// <inheritdoc />
    public bool TryResolve(object message, string? tenantId, out SagaCorrelationResolution? resolution)
    {
        ArgumentNullException.ThrowIfNull(message);

        resolution = null;

        if (!_registrations.TryGetValue(message.GetType(), out var registration))
        {
            return false;
        }

        var businessKey = registration.KeySelector(message);

        if (string.IsNullOrWhiteSpace(businessKey))
        {
            return false;
        }

        resolution = new SagaCorrelationResolution(
            new SagaCorrelation
            {
                CorrelationId = businessKey,
                SagaDefinitionId = registration.SagaDefinitionId,
                TenantId = tenantId
            },
            registration.CanStart);

        return true;
    }

    /// <summary>
    ///     Gets every registered saga definition identifier for composition validation.
    /// </summary>
    /// <returns>The registered definition identifiers in registration order.</returns>
    internal IReadOnlyList<SagaCorrelationRegistration> CollectRegistrations()
    {
        return [.. _registrations.Values];
    }

    /// <summary>
    ///     Registers one message business-key entry following the single conflict rule.
    /// </summary>
    /// <param name="messageType">The CLR message type the registration applies to.</param>
    /// <param name="sagaDefinitionId">The saga definition identifier that owns the instance.</param>
    /// <param name="keySelector">The untyped selector that extracts the business key from a message.</param>
    /// <param name="canStart">Whether the message may create the saga instance when no row exists.</param>
    /// <param name="sourceSelector">The original selector passed by the caller, used for repeat detection.</param>
    /// <exception cref="DurableStorageConfigurationException">
    ///     A conflicting registration already exists for <paramref name="messageType" />.
    /// </exception>
    /// <remarks>
    ///     Only the same selector instance counts as an identical repeat, because two separately written lambdas
    ///     may extract different keys even when they name the same message type and saga definition.
    /// </remarks>
    private void Register(
        Type messageType,
        string sagaDefinitionId,
        Func<object, string?> keySelector,
        bool canStart,
        Delegate sourceSelector)
    {
        if (_registrations.TryGetValue(messageType, out var existing))
        {
            if (string.Equals(existing.SagaDefinitionId, sagaDefinitionId, StringComparison.Ordinal) &&
                existing.CanStart == canStart &&
                ReferenceEquals(existing.SourceSelector, sourceSelector))
            {
                return;
            }

            throw new DurableStorageConfigurationException(
                $"Conflicting saga correlation registrations for message type '{messageType.FullName}': " +
                $"existing {Describe(existing)} conflicts with requested {Describe(sagaDefinitionId, canStart)}.");
        }

        _registrations[messageType] = new SagaCorrelationRegistration(
            messageType,
            sagaDefinitionId,
            keySelector,
            canStart,
            sourceSelector);
    }

    /// <summary>
    ///     Describes one stored registration for a composition conflict message.
    /// </summary>
    /// <param name="registration">The stored registration.</param>
    /// <returns>The human-readable registration description.</returns>
    private static string Describe(SagaCorrelationRegistration registration)
    {
        return Describe(registration.SagaDefinitionId, registration.CanStart);
    }

    /// <summary>
    ///     Describes one requested registration for a composition conflict message.
    /// </summary>
    /// <param name="sagaDefinitionId">The saga definition identifier that owns the instance.</param>
    /// <param name="canStart">Whether the message may create the saga instance when no row exists.</param>
    /// <returns>The human-readable registration description.</returns>
    private static string Describe(string sagaDefinitionId, bool canStart)
    {
        var kind = canStart ? "StartsWith" : "ContinuesWith";

        return $"{kind} for saga definition '{sagaDefinitionId}'";
    }
}
