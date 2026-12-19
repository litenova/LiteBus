using System;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Messaging.ContextLoading;

/// <summary>
///     Scoped carrier that hands a loader's value to the handlers of the active mediation.
/// </summary>
/// <typeparam name="TContext">The loaded context type.</typeparam>
/// <remarks>
///     <para>
///         A loader runs in the context-load stage, after the pre-handler stage and before any handler is
///         constructed, so it cannot hand its value to a handler directly. <see cref="PipelineDispatch" /> stores
///         the value on the ambient execution context under <see cref="LoadedContext{TContext}" /> instead, and
///         this carrier reads it back when a downstream handler takes <see cref="IMessageContext{TContext}" />
///         through its constructor.
///     </para>
///     <para>
///         Registered scoped, so one mediation resolves one instance and a nested mediation resolves its own.
///         Reading <see cref="Value" /> outside a mediation, or in one whose loader did not run, is a wiring error:
///         the startup composition check names the missing loader, and a loader excluded by mediation tags leaves
///         the same empty slot a guard that never ran would.
///     </para>
/// </remarks>
public sealed class MessageContext<TContext> : IMessageContext<TContext>
{
    /// <summary>
    ///     The execution context of the mediation in flight, read for the loaded value its loader published.
    /// </summary>
    private readonly IExecutionContext _executionContext;

    /// <summary>
    ///     Initializes a new instance of the <see cref="MessageContext{TContext}" /> class.
    /// </summary>
    /// <param name="executionContext">The execution context of the mediation in flight.</param>
    /// <exception cref="ArgumentNullException"><paramref name="executionContext" /> is <see langword="null" />.</exception>
    public MessageContext(IExecutionContext executionContext)
    {
        ArgumentNullException.ThrowIfNull(executionContext);

        _executionContext = executionContext;
    }

    /// <summary>
    ///     Gets the loaded context published for the current mediation.
    /// </summary>
    /// <value>The value the registered loader produced for the mediated message.</value>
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
