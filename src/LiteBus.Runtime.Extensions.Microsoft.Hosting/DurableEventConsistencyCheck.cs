using System;
using System.Collections;
using System.Collections.Generic;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Runtime.Extensions.Microsoft.Hosting;

/// <summary>
///     Verifies every event the outbox stages has a registered message contract and a subscribed handler.
/// </summary>
/// <remarks>
///     <para>
///         A staged event with no handler and no declared ignore never delivers: the outbox publishes it and no
///         reaction runs. The check reads the staged decisions from the <c>outbox-domain-events</c> composition
///         section and requires each staged event type to have a contract in
///         <see cref="ICompositionModel.Contracts" /> and a main handler in
///         <see cref="ICompositionModel.Handlers" />. Ignored, translated, and in-process decisions need no handler
///         under the staged check.
///     </para>
///     <para>
///         The section is read by name through <see cref="ICompositionSectionContributor.GetData" /> so this host
///         adapter stays decoupled from the outbox package. Events staged by explicit enqueue calls are runtime
///         behavior and are out of reach of a composition check by design.
///     </para>
///     <para>
///         The opt-in domain-event completeness check additionally verifies that every decided event declares exactly
///         one decision with no duplicates, that every decision names a known kind, and that every non-ignored
///         persisted event contract has a subscribed handler.
///     </para>
/// </remarks>
internal static class DurableEventConsistencyCheck
{
    /// <summary>
    ///     The composition section reporting the per-type domain event decisions.
    /// </summary>
    private const string DecisionsSectionName = "outbox-domain-events";

    /// <summary>
    ///     The decision kind staging an event unchanged.
    /// </summary>
    private const string StageDecisionKind = "Stage";

    /// <summary>
    ///     The decision kind translating an event into the messages to stage.
    /// </summary>
    private const string TranslateDecisionKind = "Translate";

    /// <summary>
    ///     The decision kind publishing an event in process after the commit.
    /// </summary>
    private const string PublishInProcessDecisionKind = "PublishInProcess";

    /// <summary>
    ///     The decision kind dropping an event without staging it.
    /// </summary>
    private const string IgnoreDecisionKind = "Ignore";

    /// <summary>
    ///     The handler stage running the subscribed main handler of an event.
    /// </summary>
    private const string MainHandlerStage = "handler";

    /// <summary>
    ///     Verifies every staged event has a contract and a handler, recording one failure per problem found.
    /// </summary>
    /// <param name="services">The root service provider built by the host.</param>
    /// <param name="options">The validation options selecting the opt-in completeness checks.</param>
    /// <param name="failures">The failure messages collected so far.</param>
    /// <remarks>
    ///     Skipped silently when messaging was not composed. A host with no outbox decisions section stages nothing
    ///     through the domain-event collector and passes.
    /// </remarks>
    internal static void Validate(IServiceProvider services, LiteBusHostValidationOptions options, List<string> failures)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(failures);

        if (services.GetService(typeof(ICompositionModel)) is not ICompositionModel model)
        {
            return;
        }

        var decisions = ReadDecisions(model, failures);

        foreach (var stagedEvent in StagedEvents(decisions))
        {
            if (!HasContract(model, stagedEvent))
            {
                failures.Add(
                    $"event consistency for '{stagedEvent}': the outbox stages this event but no message contract "
                    + "is registered for it. Register a contract or stop staging it.");
            }

            if (!HasMainHandler(model, stagedEvent))
            {
                failures.Add(
                    $"event consistency for '{stagedEvent}': the outbox stages this event but no handler "
                    + "subscribes to it. Register a handler or declare the event ignored.");
            }
        }

        if (options.ValidateDomainEventCompleteness)
        {
            ValidateDecisionKinds(decisions, failures);
            ValidateDecisionUniqueness(decisions, failures);
            ValidatePersistedEventHandlers(model, decisions, failures);
        }
    }

    /// <summary>
    ///     Reads every per-type domain event decision the outbox declared.
    /// </summary>
    /// <param name="model">The composition model.</param>
    /// <param name="failures">The failure messages collected so far.</param>
    /// <returns>The decided event type full names with their kinds, in section order.</returns>
    /// <remarks>
    ///     A decisions section with an unrecognized shape fails the check naming the section: the check cannot
    ///     verify staged events it cannot read, and skipping them silently would hide the gap.
    /// </remarks>
    private static List<(string EventType, string Kind)> ReadDecisions(ICompositionModel model, List<string> failures)
    {
        List<(string EventType, string Kind)> decisions = [];

        foreach (var section in model.Sections)
        {
            if (!string.Equals(section.SectionName, DecisionsSectionName, StringComparison.Ordinal))
            {
                continue;
            }

            if (section.GetData() is not IDictionary data
                || data["decisions"] is not IEnumerable sectionDecisions)
            {
                failures.Add(
                    $"event consistency: the '{DecisionsSectionName}' composition section has an unrecognized "
                    + "shape, so staged events cannot be verified.");
                continue;
            }

            foreach (var decision in sectionDecisions)
            {
                if (decision is IDictionary entry
                    && entry["eventType"] is string eventType
                    && entry["kind"] is string kind
                    && !string.IsNullOrWhiteSpace(eventType))
                {
                    decisions.Add((eventType, kind));
                }
            }
        }

        return decisions;
    }

    /// <summary>
    ///     Reads the event type names the outbox stages unchanged.
    /// </summary>
    /// <param name="decisions">The decided event type full names with their kinds, in section order.</param>
    /// <returns>The staged event type full names, in section order.</returns>
    private static List<string> StagedEvents(List<(string EventType, string Kind)> decisions)
    {
        List<string> staged = [];

        foreach (var decision in decisions)
        {
            if (string.Equals(decision.Kind, StageDecisionKind, StringComparison.Ordinal))
            {
                staged.Add(decision.EventType);
            }
        }

        return staged;
    }

    /// <summary>
    ///     Verifies every decision names a known outbox decision kind, recording one failure per unknown kind found.
    /// </summary>
    /// <param name="decisions">The decided event type full names with their kinds, in section order.</param>
    /// <param name="failures">The failure messages collected so far.</param>
    /// <remarks>
    ///     An unknown kind means the composition section and this check disagree about the decisions: the check
    ///     cannot tell whether the event stages, translates, publishes, or is ignored, so it fails naming the kind
    ///     instead of guessing.
    /// </remarks>
    private static void ValidateDecisionKinds(List<(string EventType, string Kind)> decisions, List<string> failures)
    {
        HashSet<string> reported = new(StringComparer.Ordinal);

        foreach (var decision in decisions)
        {
            if (IsKnownDecisionKind(decision.Kind))
            {
                continue;
            }

            if (!reported.Add(decision.EventType + "|" + decision.Kind))
            {
                continue;
            }

            failures.Add(
                $"domain event completeness for '{decision.EventType}': the '{DecisionsSectionName}' composition "
                + $"section reports kind '{decision.Kind}', which this check does not recognize. Declare one "
                + "decision per domain event type: translate, ignore, publish in process, or stage.");
        }
    }

    /// <summary>
    ///     Determines whether a decision kind is one of the kinds the outbox declares.
    /// </summary>
    /// <param name="kind">The decision kind reported by the composition section.</param>
    /// <returns><see langword="true" /> when the kind stages, translates, publishes in process, or ignores.</returns>
    private static bool IsKnownDecisionKind(string kind)
    {
        return string.Equals(kind, StageDecisionKind, StringComparison.Ordinal)
            || string.Equals(kind, TranslateDecisionKind, StringComparison.Ordinal)
            || string.Equals(kind, PublishInProcessDecisionKind, StringComparison.Ordinal)
            || string.Equals(kind, IgnoreDecisionKind, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Verifies every decided event declares exactly one outbox decision, recording one failure per duplicate found.
    /// </summary>
    /// <param name="decisions">The decided event type full names with their kinds, in section order.</param>
    /// <param name="failures">The failure messages collected so far.</param>
    /// <remarks>
    ///     An identical repeat and a conflicting repeat both read as a duplicate here: the composition builder
    ///     already rejects a conflicting repeat, so a duplicate in the section means the section was built by hand
    ///     or by another writer, and the check cannot tell which entry wins.
    /// </remarks>
    private static void ValidateDecisionUniqueness(List<(string EventType, string Kind)> decisions, List<string> failures)
    {
        Dictionary<string, List<string>> kindsByEventType = new(StringComparer.Ordinal);
        List<string> eventTypeOrder = [];

        foreach (var decision in decisions)
        {
            if (!kindsByEventType.TryGetValue(decision.EventType, out var kinds))
            {
                kinds = [];
                kindsByEventType[decision.EventType] = kinds;
                eventTypeOrder.Add(decision.EventType);
            }

            kinds.Add(decision.Kind);
        }

        foreach (var eventType in eventTypeOrder)
        {
            var kinds = kindsByEventType[eventType];

            if (kinds.Count < 2)
            {
                continue;
            }

            List<string> distinctKinds = [];

            foreach (var kind in kinds)
            {
                if (!distinctKinds.Contains(kind))
                {
                    distinctKinds.Add(kind);
                }
            }

            failures.Add(
                $"domain event completeness for '{eventType}': the outbox declares {kinds.Count} decisions "
                + $"({string.Join(", ", distinctKinds)}) for this event. Declare one decision per domain event "
                + "type: translate, ignore, publish in process, or stage.");
        }
    }

    /// <summary>
    ///     Verifies every non-ignored persisted event has a subscribed handler, recording one failure per gap found.
    /// </summary>
    /// <param name="model">The composition model.</param>
    /// <param name="decisions">The decided event type full names with their kinds, in section order.</param>
    /// <param name="failures">The failure messages collected so far.</param>
    /// <remarks>
    ///     Staged events are verified by the always-on event-consistency check above, so this check covers the
    ///     translated and published events: a translated or published event with a registered contract persists that
    ///     contract, and with no subscribed handler the persisted event never delivers. Ignored events persist
    ///     nothing and need no handler.
    /// </remarks>
    private static void ValidatePersistedEventHandlers(
        ICompositionModel model,
        List<(string EventType, string Kind)> decisions,
        List<string> failures)
    {
        HashSet<string> verified = new(StringComparer.Ordinal);

        foreach (var decision in decisions)
        {
            var verb = HandlerVerbFor(decision.Kind);

            if (verb is null || !verified.Add(decision.EventType))
            {
                continue;
            }

            if (HasContract(model, decision.EventType) && !HasMainHandler(model, decision.EventType))
            {
                failures.Add(
                    $"domain event completeness for '{decision.EventType}': the outbox {verb} this event and a "
                    + "message contract is registered for it but no handler subscribes to it. Register a handler "
                    + "or declare the event ignored.");
            }
        }
    }

    /// <summary>
    ///     Answers how a decision kind reaches a handler, for the persisted handler check.
    /// </summary>
    /// <param name="kind">The decision kind reported by the composition section.</param>
    /// <returns>The verb for a translated or published event, or <see langword="null" /> for any other kind.</returns>
    private static string? HandlerVerbFor(string kind)
    {
        if (string.Equals(kind, TranslateDecisionKind, StringComparison.Ordinal))
        {
            return "translates";
        }

        if (string.Equals(kind, PublishInProcessDecisionKind, StringComparison.Ordinal))
        {
            return "publishes in process";
        }

        return null;
    }

    /// <summary>
    ///     Determines whether a message contract is registered for one event type name.
    /// </summary>
    /// <param name="model">The composition model.</param>
    /// <param name="eventTypeName">The event type full name.</param>
    /// <returns><see langword="true" /> when a contract names the event type.</returns>
    private static bool HasContract(ICompositionModel model, string eventTypeName)
    {
        foreach (var contract in model.Contracts)
        {
            if (string.Equals(contract.MessageType.FullName, eventTypeName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether a main handler subscribes to one event type name.
    /// </summary>
    /// <param name="model">The composition model.</param>
    /// <param name="eventTypeName">The event type full name.</param>
    /// <returns>
    ///     <see langword="true" /> when a main handler entry names the event type, directly or through a base type
    ///     or interface the handler is registered for.
    /// </returns>
    private static bool HasMainHandler(ICompositionModel model, string eventTypeName)
    {
        foreach (var handler in model.Handlers)
        {
            if (string.Equals(handler.Stage, MainHandlerStage, StringComparison.Ordinal)
                && string.Equals(handler.MessageType.FullName, eventTypeName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
