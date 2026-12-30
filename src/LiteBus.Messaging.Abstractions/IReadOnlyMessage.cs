namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Marks a message whose handling only reads state and produces no side effects.
/// </summary>
/// <remarks>
///     <para>
///         <c>IQuery</c> derives from this contract, and custom message types mediated directly through
///         <see cref="IMessageMediator" /> may implement it to declare read-only semantics without adopting the query
///         axis.
///     </para>
///     <para>
///         Analyzers use this contract in two ways: handlers of read-only messages are checked for side-effecting
///         dependencies (LB1003), and command handlers may mediate read-only messages without violating the nested
///         mediation rule (LB1023).
///     </para>
/// </remarks>
public interface IReadOnlyMessage;
