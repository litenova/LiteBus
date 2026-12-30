using System;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Messaging.ContextLoading;

/// <summary>
///     Scoped carrier that hands a loader's value to the handlers of the active mediation.
/// </summary>
/// <typeparam name="TContext">The loaded context type.</typeparam>
/// <remarks>
///     A loader runs before any handler is constructed, so <see cref="PipelineDispatch" /> stores its value on the
///     ambient execution context under <see cref="LoadedContext{TContext}" />, and this carrier reads it back when a
///     handler takes <see cref="IMessageContext{TContext}" /> through its constructor. Registered scoped, so one
///     mediation resolves one instance and a nested mediation resolves its own. Reading <see cref="Value" /> outside
///     a mediation, or in one whose loader did not run, throws <see cref="InvalidOperationException" />.
/// </remarks>
public sealed class MessageContext<TContext> : IMessageContext<TContext>
{
    private readonly IExecutionContext _executionContext;

    /// <summary>
    ///     Creates a carrier reading the loaded context from the mediation in flight.
    /// </summary>
    /// <param name="executionContext">Execution context of the mediation in flight.</param>
    /// <exception cref="ArgumentNullException"><paramref name="executionContext" /> is <see langword="null" />.</exception>
    public MessageContext(IExecutionContext executionContext)
    {
        ArgumentNullException.ThrowIfNull(executionContext);

        _executionContext = executionContext;
    }

    /// <summary>
    ///     Gets the loaded context published for the current mediation.
    /// </summary>
    /// <value>Value the registered loader produced for the mediated message.</value>
    /// <exception cref="InvalidOperationException">
    ///     No loader published a value for this mediation. A handler reaches this when no
    ///     <see cref="IMessageContextLoader{TMessage, TContext}" /> is registered for its message, when registration
    ///     was skipped by mediation tags, or when the carrier is resolved outside any mediation.
    /// </exception>
    public TContext Value
    {
        get
        {
            if (_executionContext.Data.TryGet<LoadedContext<TContext>>(out var stored))
            {
                return stored.Value;
            }

            throw new InvalidOperationException(
                $"No context of type '{typeof(TContext).Name}' was loaded for this mediation. Register an "
                + $"'IMessageContextLoader<TMessage, {typeof(TContext).Name}>' for the message type, or read the "
                + "context only from handlers of a mediation whose loader ran.");
        }
    }
}
