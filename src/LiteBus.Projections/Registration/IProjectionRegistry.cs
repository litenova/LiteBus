using System.Collections.Generic;

namespace LiteBus.Projections;

/// <summary>
///     Exposes the projection registrations collected by <see cref="ProjectionModuleBuilder" />.
/// </summary>
public interface IProjectionRegistry
{
    /// <summary>
    ///     Finds the registration for one stable projection name.
    /// </summary>
    /// <param name="projectionName">The stable projection name.</param>
    /// <returns>The registration, or <see langword="null" /> when the name is unknown.</returns>
    ProjectionDescriptor? Find(string projectionName);

    /// <summary>
    ///     Lists every projection registration in name order.
    /// </summary>
    /// <returns>The ordered projection registrations.</returns>
    IReadOnlyList<ProjectionDescriptor> List();
}
