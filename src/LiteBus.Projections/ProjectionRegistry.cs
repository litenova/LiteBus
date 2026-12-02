using System;
using System.Collections.Generic;
using System.Linq;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Projections;

/// <summary>
///     Default in-memory registry that maps stable projection names to projection descriptors.
/// </summary>
public sealed class ProjectionRegistry : IProjectionRegistry
{
    /// <summary>
    ///     The projection descriptors keyed by stable projection name.
    /// </summary>
    private readonly Dictionary<string, ProjectionDescriptor> descriptors = new(StringComparer.Ordinal);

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

        if (this.descriptors.TryGetValue(descriptor.ProjectionName, out var existing))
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

        this.descriptors[descriptor.ProjectionName] = descriptor;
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

        this.descriptors[descriptor.ProjectionName] = descriptor;
        return this;
    }

    /// <inheritdoc />
    public ProjectionDescriptor? Find(string projectionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);

        return this.descriptors.TryGetValue(projectionName, out var descriptor) ? descriptor : null;
    }

    /// <inheritdoc />
    public IReadOnlyList<ProjectionDescriptor> List()
    {
        return this.descriptors.Values.OrderBy(descriptor => descriptor.ProjectionName, StringComparer.Ordinal).ToArray();
    }
}
