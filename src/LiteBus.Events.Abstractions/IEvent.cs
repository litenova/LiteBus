namespace LiteBus.Events.Abstractions;

/// <summary>
///     Marks a type as a fact that has occurred and can be broadcast to zero or more handlers.
/// </summary>
/// <remarks>
///     Unlike a command, an event has no single handler: every registered handler for its type reacts. Publishing
///     completes successfully when no handler is registered, unless
///     <see cref="EventMediationSettings.ThrowIfNoHandlerFound" /> is <see langword="true" />.
/// </remarks>
public interface IEvent;
