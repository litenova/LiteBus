using System.Collections.Generic;
using System.Linq;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga.Orchestration;

/// <summary>
///     Orders orchestrator steps so every step runs after the steps its <see cref="SagaStep{TState}.After" /> names.
/// </summary>
internal static class SagaOrchestratorSteps
{
    /// <summary>
    ///     Orders workflow steps so every step runs after the steps its <c>After</c> names, keeping registration order between independent steps.
    /// </summary>
    /// <typeparam name="TState">The orchestrator state type.</typeparam>
    /// <param name="sagaDefinitionId">The saga definition identifier that owns the steps, named in composition failures.</param>
    /// <param name="steps">The workflow steps in registration order.</param>
    /// <returns>The steps in an order that respects every <c>After</c> edge.</returns>
    /// <exception cref="DurableStorageConfigurationException">
    ///     A step key repeats, an <c>After</c> entry names a missing step, or the <c>After</c> edges form a cycle.
    /// </exception>
    internal static IReadOnlyList<SagaStep<TState>> OrderSteps<TState>(string sagaDefinitionId, IReadOnlyList<SagaStep<TState>> steps)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sagaDefinitionId);
        ArgumentNullException.ThrowIfNull(steps);

        var byKey = new Dictionary<string, SagaStep<TState>>(StringComparer.Ordinal);

        foreach (var step in steps)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(step.Key);

            if (!byKey.TryAdd(step.Key, step))
            {
                throw new DurableStorageConfigurationException(
                    $"Saga orchestrator for saga definition '{sagaDefinitionId}' defines step key '{step.Key}' more than once.");
            }
        }

        var outstanding = new Dictionary<string, int>(StringComparer.Ordinal);
        var followers = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var step in steps)
        {
            var distinctAfter = new HashSet<string>(step.After ?? [], StringComparer.Ordinal);

            foreach (var dependency in distinctAfter)
            {
                if (!byKey.ContainsKey(dependency))
                {
                    throw new DurableStorageConfigurationException(
                        $"Saga orchestrator step '{step.Key}' for saga definition '{sagaDefinitionId}' runs after unknown step '{dependency}'.");
                }

                if (!followers.TryGetValue(dependency, out var dependentKeys))
                {
                    dependentKeys = [];
                    followers[dependency] = dependentKeys;
                }

                dependentKeys.Add(step.Key);
            }

            outstanding[step.Key] = distinctAfter.Count;
        }

        List<SagaStep<TState>> ordered = [];

        foreach (var step in steps)
        {
            if (outstanding[step.Key] == 0)
            {
                ordered.Add(step);
            }
        }

        for (var index = 0; index < ordered.Count; index++)
        {
            if (!followers.TryGetValue(ordered[index].Key, out var dependentKeys))
            {
                continue;
            }

            foreach (var dependentKey in dependentKeys)
            {
                outstanding[dependentKey]--;

                if (outstanding[dependentKey] == 0)
                {
                    ordered.Add(byKey[dependentKey]);
                }
            }
        }

        if (ordered.Count != steps.Count)
        {
            var stuck = outstanding
                .Where(pair => pair.Value > 0)
                .Select(pair => pair.Key)
                .OrderBy(key => key, StringComparer.Ordinal)
                .ToArray();

            throw new DurableStorageConfigurationException(
                $"Saga orchestrator for saga definition '{sagaDefinitionId}' has a cycle in its step ordering: " +
                string.Join(", ", stuck) + ".");
        }

        return ordered;
    }
}
