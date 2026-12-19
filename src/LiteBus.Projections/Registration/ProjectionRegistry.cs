using System;
using System.Collections.Generic;
using System.Linq;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Projections;

/// <summary>
///     Default in-memory registry that maps stable projection names to projection descriptors.
/// </summary>
/// <remarks>
///     The registry also contributes the <c>projections</c> section to the composition model, so the export
///     names every registered projection with its read model, key, event, and implementation types.
/// </remarks>
public sealed class ProjectionRegistry : IProjectionRegistry, ICompositionSectionSource
{
    /// <summary>
    ///     The projection descriptors keyed by stable projection name.
    /// </summary>
    private readonly Dictionary<string, ProjectionDescriptor> _descriptors = new(StringComparer.Ordinal);

    /// <summary>
    ///     Registers one projection descriptor.
    /// </summary>
    /// <param name="descriptor">The projection descriptor.</param>
    /// <returns>The current registry.</returns>
    /// <exception cref="LiteBusConfigurationException">
    ///     A different descriptor is already registered under the same projection name.
    /// </exception>
    /// <remarks>
    ///     An identical repeat is a no-op. A conflicting repeat fails composition so two projections cannot
    ///     claim the same deduplication name with different behavior. A deliberate override calls
    ///     <see cref="Replace" />.
    /// </remarks>
    public ProjectionRegistry Register(ProjectionDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        if (_descriptors.TryGetValue(descriptor.ProjectionName, out var existing))
        {
            if (existing.Equals(descriptor))
            {
                return this;
            }

            throw new LiteBusConfigurationException(
                $"Projection name '{descriptor.ProjectionName}' is already registered for " +
                $"'{existing.ProjectionType.FullName}'. A conflicting registration for " +
                $"'{descriptor.ProjectionType.FullName}' cannot use the same name; call Replace for a deliberate override.");
        }

        _descriptors[descriptor.ProjectionName] = descriptor;
        return this;
    }

    /// <summary>
    ///     Replaces the descriptor stored under its projection name.
    /// </summary>
    /// <param name="descriptor">The replacement projection descriptor.</param>
    /// <returns>The current registry.</returns>
    /// <remarks>
    ///     This is the deliberate override for the registration conflict rule: the caller names the
    ///     replacement explicitly instead of registering a conflicting descriptor through
    ///     <see cref="Register" />.
    /// </remarks>
    public ProjectionRegistry Replace(ProjectionDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        _descriptors[descriptor.ProjectionName] = descriptor;
        return this;
    }

    /// <inheritdoc />
    public ProjectionDescriptor? Find(string projectionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);

        return _descriptors.TryGetValue(projectionName, out var descriptor) ? descriptor : null;
    }

    /// <inheritdoc />
    public IReadOnlyList<ProjectionDescriptor> List()
    {
        return _descriptors.Values.OrderBy(descriptor => descriptor.ProjectionName, StringComparer.Ordinal).ToArray();
    }

    /// <inheritdoc />
    public string SectionName => "projections";

    /// <inheritdoc />
    public object? GetData()
    {
        var descriptors = List();

        if (descriptors.Count == 0)
        {
            return null;
        }

        List<SortedDictionary<string, object?>> projections = new(descriptors.Count);

        foreach (var descriptor in descriptors)
        {
            projections.Add(new SortedDictionary<string, object?>(StringComparer.Ordinal)
            {
                ["name"] = descriptor.ProjectionName,
                ["readModelType"] = descriptor.ReadModelType.FullName ?? descriptor.ReadModelType.Name,
                ["keyType"] = descriptor.KeyType.FullName ?? descriptor.KeyType.Name,
                ["eventType"] = descriptor.EventType.FullName ?? descriptor.EventType.Name,
                ["projectionType"] = descriptor.ProjectionType.FullName ?? descriptor.ProjectionType.Name,
                ["isStateful"] = descriptor.IsStateful,
                ["subscriberName"] = descriptor.SubscriberName,
                ["dispatchImmediately"] = descriptor.DispatchImmediately,
                ["hasEventIdSelector"] = descriptor.EventIdSelector is not null,
                ["contextType"] = descriptor.ContextType?.FullName ?? descriptor.ContextType?.Name,
            });
        }

        return new SortedDictionary<string, object?>(StringComparer.Ordinal)
        {
            ["projections"] = projections,
        };
    }
}
