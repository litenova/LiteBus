using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Specifies the execution priority for an event handler.
/// </summary>
/// <remarks>
///     Lower priority numbers run before higher numbers, and handlers sharing a number form one group. Handlers without the attribute use priority <c>0</c>.
/// </remarks>
/// <example>
///     <code><![CDATA[
/// [HandlerPriority(1)]
/// public class ValidationHandler : IEventHandler<OrderCreated>
/// {
///     // Runs in priority group 1.
/// }
///
/// [HandlerPriority(2)]
/// public class ProcessingHandler : IEventHandler<OrderCreated>
/// {
///     // Runs in priority group 2, after group 1 completes.
/// }
///
/// [HandlerPriority(2)]
/// public class NotificationHandler : IEventHandler<OrderCreated>
/// {
///     // Runs in priority group 2, alongside ProcessingHandler.
/// }
/// ]]></code>
/// </example>
[AttributeUsage(AttributeTargets.Class)]
public sealed class HandlerPriorityAttribute : Attribute
{
    /// <summary>
    ///     Stores the execution priority for the annotated handler without range validation.
    /// </summary>
    /// <param name="priority">The priority number assigned to the annotated handler. Lower numbers run before higher numbers.</param>
    public HandlerPriorityAttribute(int priority)
    {
        Priority = priority;
    }

    /// <summary>
    ///     Gets the execution priority number.
    /// </summary>
    /// <value>
    ///     The priority number where lower values execute before higher values.
    /// </value>
    public int Priority { get; }
}
