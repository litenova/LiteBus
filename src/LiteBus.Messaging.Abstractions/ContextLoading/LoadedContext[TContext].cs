namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Carries the value one context loader produced for the active mediation.
/// </summary>
/// <typeparam name="TContext">The loaded context type.</typeparam>
/// <param name="Value">The loaded context.</param>
/// <remarks>
///     Stored on the ambient execution context under this wrapper rather than under
///     <typeparamref name="TContext" /> directly, so a pre-handler that hands a resolved value of the same type
///     forward through <see cref="IHandleContextData" /> cannot collide with the loaded slot. The scoped
///     <see cref="IMessageContext{TContext}" /> carrier reads the value back when a downstream handler is
///     constructed.
/// </remarks>
public sealed record LoadedContext<TContext>(TContext Value);
