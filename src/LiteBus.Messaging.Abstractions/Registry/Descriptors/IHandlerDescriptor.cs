using System;
using System.Collections.Generic;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Registration metadata for one handler: message type, priority, sequence, tags, and contract.
/// </summary>
public interface IHandlerDescriptor
{
    /// <summary>
    ///     Message type the handler is registered for. A generic message type is its type definition.
    /// </summary>
    Type MessageType { get; }

    /// <summary>
    ///     Execution priority within its stage. Lower values run first.
    /// </summary>
    int Priority { get; }

    /// <summary>
    ///     Registration sequence assigned when the descriptor entered the registry. Lower values registered earlier.
    /// </summary>
    /// <remarks>
    ///     Breaks <see cref="Priority" /> ties in registration order, so handler order is stable.
    /// </remarks>
    int RegistrationSequence { get; }

    /// <summary>
    ///     Tags assigned to the handler at registration, used to filter handlers for one mediation.
    /// </summary>
    IReadOnlyCollection<string> Tags { get; }

    /// <summary>
    ///     Concrete handler implementation type resolved from the dispatch scope.
    /// </summary>
    Type HandlerType { get; }

    /// <summary>
    ///     Stable subscriber name given to this handler at registration.
    /// </summary>
    /// <value>
    ///     The <see cref="SubscriberNameAttribute" /> name declared on the handler type, or the explicit name passed
    ///     when the handler type was registered, such as the projection name a projection module registers its
    ///     adapter with. <see langword="null" /> when the registration names none, in which case per-handler
    ///     delivery records the handler's full type name.
    /// </value>
    /// <remarks>
    ///     The default implementation returns <see langword="null" />. A custom descriptor reports no
    ///     subscriber name unless it overrides this property.
    /// </remarks>
    string? SubscriberName => null;

    /// <summary>
    ///     Handler contract this descriptor was discovered from, such as
    ///     <c>IMessagePostHandler&lt;PlaceOrderCommand, OrderId&gt;</c>.
    /// </summary>
    /// <remarks>
    ///     The pipeline invokes the handler through this contract. It is open, with generic parameters, when
    ///     the handler is registered for a generic message type definition.
    /// </remarks>
    Type ContractType { get; }
}
