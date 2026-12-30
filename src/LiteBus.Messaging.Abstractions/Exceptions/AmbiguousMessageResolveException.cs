using System;
using System.Collections.Generic;
using System.Linq;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Thrown when a message resolve strategy finds more than one equally specific assignable descriptor.
/// </summary>
public sealed class AmbiguousMessageResolveException : Exception
{
    /// <summary>
    ///     Creates the exception for a message type with more than one equally specific descriptor.
    /// </summary>
    /// <param name="messageType">The runtime message type that could not be resolved unambiguously.</param>
    /// <param name="resolveStrategyType">The resolve strategy that detected the ambiguity.</param>
    /// <exception cref="ArgumentNullException"><paramref name="messageType" /> or <paramref name="resolveStrategyType" /> is <see langword="null" />.</exception>
    public AmbiguousMessageResolveException(Type messageType, Type resolveStrategyType)
        : base(BuildMessage(messageType, resolveStrategyType))
    {
        MessageType = messageType;
        ResolveStrategyType = resolveStrategyType;
        Candidates = [];
    }

    /// <summary>
    ///     Creates the exception with the ambiguous candidate message types.
    /// </summary>
    /// <param name="messageType">The runtime message type that could not be resolved unambiguously.</param>
    /// <param name="resolveStrategyType">The resolve strategy that detected the ambiguity.</param>
    /// <param name="candidates">The equally specific registered message types that collided.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="messageType" />, <paramref name="resolveStrategyType" />, or <paramref name="candidates" /> is
    ///     <see langword="null" />.
    /// </exception>
    public AmbiguousMessageResolveException(
        Type messageType,
        Type resolveStrategyType,
        IReadOnlyList<Type> candidates)
        : base(BuildMessage(messageType, resolveStrategyType, candidates))
    {
        MessageType = messageType;
        ResolveStrategyType = resolveStrategyType;
        Candidates = candidates;
    }

    /// <summary>
    ///     Gets the runtime message type that could not be resolved unambiguously.
    /// </summary>
    /// <value>The runtime message type that could not be resolved unambiguously.</value>
    public Type MessageType { get; }

    /// <summary>
    ///     Gets the resolve strategy that detected the ambiguity.
    /// </summary>
    /// <value>The resolve strategy type that detected the ambiguity.</value>
    public Type ResolveStrategyType { get; }

    /// <summary>
    ///     Gets the equally specific registered message types that collided.
    /// </summary>
    /// <value>
    ///     The colliding message types, or an empty list when the exception was created without candidates.
    /// </value>
    public IReadOnlyList<Type> Candidates { get; }

    private static string BuildMessage(Type messageType, Type resolveStrategyType)
    {
        ArgumentNullException.ThrowIfNull(messageType);
        ArgumentNullException.ThrowIfNull(resolveStrategyType);

        return
            $"More than one message descriptor is assignable from '{messageType.FullName ?? messageType.Name}' " +
            $"using resolve strategy '{resolveStrategyType.FullName ?? resolveStrategyType.Name}'. " +
            "Register handlers for a single most-derived message type or use a more specific resolve strategy.";
    }

    private static string BuildMessage(
        Type messageType,
        Type resolveStrategyType,
        IReadOnlyList<Type> candidates)
    {
        ArgumentNullException.ThrowIfNull(messageType);
        ArgumentNullException.ThrowIfNull(resolveStrategyType);
        ArgumentNullException.ThrowIfNull(candidates);

        var candidateNames = candidates.Count == 0
            ? "(none)"
            : string.Join(", ", candidates.Select(candidate => $"'{candidate.FullName ?? candidate.Name}'"));

        return
            $"More than one message descriptor is assignable from '{messageType.FullName ?? messageType.Name}' " +
            $"using resolve strategy '{resolveStrategyType.FullName ?? resolveStrategyType.Name}'. " +
            $"Ambiguous candidates: {candidateNames}. " +
            "Register handlers for a single most-derived message type or use a more specific resolve strategy.";
    }
}
