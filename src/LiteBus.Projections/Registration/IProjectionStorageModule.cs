using LiteBus.Runtime.Abstractions;

namespace LiteBus.Projections;

/// <summary>
///     Marks a module that provides projection read-model storage for one persistence technology.
/// </summary>
/// <remarks>
///     The owning <see cref="ProjectionModule" /> declares the selected storage module as its child so the
///     storage bindings build before the projection registrations that use them.
/// </remarks>
public interface IProjectionStorageModule : IModule
{
}
