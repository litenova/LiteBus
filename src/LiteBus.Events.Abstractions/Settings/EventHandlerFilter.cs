using LiteBus.Messaging.Abstractions;

namespace LiteBus.Events.Abstractions;

/// <summary>
///     Decides whether an event handler runs for an event, based on the handler descriptor.
/// </summary>
/// <param name="descriptor">The descriptor of the handler being considered.</param>
/// <returns>
///     <see langword="true" /> when the handler should execute; otherwise, <see langword="false" />.
/// </returns>
/// <remarks>
///     Assign the predicate to <see cref="EventRoutingSettings.HandlerPredicate" />. It is evaluated for each
///     candidate handler descriptor before the handler is resolved, in addition to tag filtering, and a
///     <see langword="false" /> result excludes the handler from the mediation. The descriptor exposes the
///     handler type, message type, priority, and tags to decide on.
/// </remarks>
/// <example>
///     Run only handlers whose type name contains "Audit":
///     <code>
///         EventHandlerFilter auditOnly = descriptor => descriptor.HandlerType.Name.Contains("Audit");
///     </code>
/// </example>
public delegate bool EventHandlerFilter(IHandlerDescriptor descriptor);
