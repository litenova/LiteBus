namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Exposes the context an <see cref="IMessageContextLoader{TMessage, TContext}" /> loaded for the active mediation scope.
/// </summary>
/// <typeparam name="TContext">The loaded context type.</typeparam>
public interface IMessageContext<out TContext>
{
    /// <summary>
    ///     Gets the loaded context for the current mediation.
    /// </summary>
    TContext Value { get; }
}
