using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Outbox.DomainEvents;

/// <summary>
///     The per-type domain event decisions collected from the outbox builder, read by the staging completion handler.
/// </summary>
/// <remarks>
///     <para>
///         Each drained event is matched by exact runtime type against one decision: translate through a registered
///         translator, drop without staging, publish in process after the commit, or stage unchanged. An event type
///         with no decision follows <see cref="UndecidedPolicy" />.
///     </para>
///     <para>
///         Registered once as a singleton by the outbox module and built from the builder before any mediation runs, so
///         decisions are fixed for the life of the composition.
///     </para>
/// </remarks>
internal sealed class DomainEventDecisions
{
    private readonly Dictionary<Type, DomainEventTranslatorRegistration> _translators;

    private readonly HashSet<Type> _ignored;

    private readonly HashSet<Type> _publishedInProcess;

    private readonly HashSet<Type> _staged;

    internal DomainEventDecisions(
        IReadOnlyDictionary<Type, DomainEventTranslatorRegistration> translators,
        IReadOnlyCollection<Type> ignored,
        IReadOnlyCollection<Type> publishedInProcess,
        UndecidedDomainEventPolicy undecidedPolicy,
        bool stageSubscribedEvents = false)
        : this(translators, ignored, publishedInProcess, [], undecidedPolicy, stageSubscribedEvents)
    {
    }

    internal DomainEventDecisions(
        IReadOnlyDictionary<Type, DomainEventTranslatorRegistration> translators,
        IReadOnlyCollection<Type> ignored,
        IReadOnlyCollection<Type> publishedInProcess,
        IReadOnlyCollection<Type> staged,
        UndecidedDomainEventPolicy undecidedPolicy,
        bool stageSubscribedEvents = false)
    {
        ArgumentNullException.ThrowIfNull(translators);
        ArgumentNullException.ThrowIfNull(ignored);
        ArgumentNullException.ThrowIfNull(publishedInProcess);
        ArgumentNullException.ThrowIfNull(staged);

        if (!Enum.IsDefined(undecidedPolicy))
        {
            throw new ArgumentOutOfRangeException(
                nameof(undecidedPolicy),
                undecidedPolicy,
                "The undecided domain event policy must be a defined value.");
        }

        _translators = new Dictionary<Type, DomainEventTranslatorRegistration>(translators);
        _ignored = new HashSet<Type>(ignored);
        _publishedInProcess = new HashSet<Type>(publishedInProcess);
        _staged = new HashSet<Type>(staged);
        UndecidedPolicy = undecidedPolicy;
        StageSubscribedEvents = stageSubscribedEvents;
    }

    /// <summary>
    ///     Gets what the staging handler does with a domain event type that has no registered decision.
    /// </summary>
    public UndecidedDomainEventPolicy UndecidedPolicy { get; }

    public bool StageSubscribedEvents { get; }

    /// <summary>
    ///     Finds the translator registration for one domain event type.
    /// </summary>
    /// <param name="eventType">The runtime type of the drained domain event.</param>
    /// <param name="registration">When this method returns <see langword="true" />, the translator registration.</param>
    /// <returns><see langword="true" /> when the event type has a translator; otherwise, <see langword="false" />.</returns>
    public bool TryGetTranslator(Type eventType, [NotNullWhen(true)] out DomainEventTranslatorRegistration? registration)
    {
        ArgumentNullException.ThrowIfNull(eventType);

        return _translators.TryGetValue(eventType, out registration);
    }

    /// <summary>
    ///     Tests whether one domain event type is dropped without staging.
    /// </summary>
    /// <param name="eventType">The runtime type of the drained domain event.</param>
    /// <returns><see langword="true" /> when the event type is ignored; otherwise, <see langword="false" />.</returns>
    public bool IsIgnored(Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);

        return _ignored.Contains(eventType);
    }

    /// <summary>
    ///     Tests whether one domain event type is published in process after the commit.
    /// </summary>
    /// <param name="eventType">The runtime type of the drained domain event.</param>
    /// <returns><see langword="true" /> when the event type publishes in process; otherwise, <see langword="false" />.</returns>
    public bool IsPublishedInProcess(Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);

        return _publishedInProcess.Contains(eventType);
    }

    /// <summary>
    ///     Tests whether one domain event type is staged unchanged.
    /// </summary>
    /// <param name="eventType">The runtime type of the drained domain event.</param>
    /// <returns><see langword="true" /> when the event type stages unchanged; otherwise, <see langword="false" />.</returns>
    public bool IsStaged(Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);

        return _staged.Contains(eventType);
    }

    internal IReadOnlyList<DomainEventDecisionRecord> DescribeDecisions()
    {
        List<DomainEventDecisionRecord> records = [];

        foreach (var eventType in _translators.Keys)
        {
            records.Add(new DomainEventDecisionRecord(eventType, DomainEventDecisionKind.Translate));
        }

        foreach (var eventType in _ignored)
        {
            records.Add(new DomainEventDecisionRecord(eventType, DomainEventDecisionKind.Ignore));
        }

        foreach (var eventType in _publishedInProcess)
        {
            records.Add(new DomainEventDecisionRecord(eventType, DomainEventDecisionKind.PublishInProcess));
        }

        foreach (var eventType in _staged)
        {
            records.Add(new DomainEventDecisionRecord(eventType, DomainEventDecisionKind.Stage));
        }

        records.Sort(static (left, right) => string.CompareOrdinal(
            left.EventType.FullName,
            right.EventType.FullName));

        return records;
    }
}
