namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Declares one piece of metadata for messages of type <typeparamref name="TMessage" />.
/// </summary>
/// <typeparam name="TMessage">The message type this definition describes.</typeparam>
/// <typeparam name="TValue">The metadata value type this definition contributes, which is also its metadata key.</typeparam>
/// <remarks>
///     <para>
///         Definitions are the compile-checked alternative to attributes. A definition class lives beside the
///         message it describes and contributes one metadata value, keyed by <typeparamref name="TValue" />, so
///         each concern gets its own definition class beside the message. Keep unrelated concerns in separate
///         definition classes; analyzer LB1028 suggests the split.
///     </para>
///     <para>
///         A definition applies to <typeparamref name="TMessage" /> and to every message assignable to it, so a
///         definition declared over a base type or a marker interface covers the messages beneath it. The most
///         derived declaration wins. Two definitions declaring the same value type for the same message are a
///         configuration error reported at registration.
///     </para>
///     <para>
///         Definition types are instantiated during registration and must expose a parameterless constructor,
///         which may be non-public. They are declarative, so they cannot take dependencies. Applications may
///         declare their own definitions over their own value types; the registry applies them without
///         interpreting the values.
///     </para>
/// </remarks>
/// <example>
///     <code><![CDATA[
/// public sealed class PlaceOrderCommandAuditDefinition : IAuditDefinition<PlaceOrderCommand>
/// {
///     public AuditDeclaration Audit => AuditDeclaration.Audited("orders.place-order");
/// }
///
/// public sealed class PlaceOrderCommandPermissionDefinition : IPermissionDefinition<PlaceOrderCommand>
/// {
///     public RequiredPermission Required => Permissions.Orders.Place;
/// }
/// ]]></code>
/// </example>
public interface IMessageDefinition<TMessage, out TValue> : IMessageDefinition
    where TMessage : notnull
    where TValue : notnull
{
    /// <summary>
    ///     The metadata value contributed by this definition.
    /// </summary>
    TValue Value { get; }
}
