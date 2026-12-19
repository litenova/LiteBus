using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Loads the context a message handler needs, once per mediation, after the validation and pre-handler stages.
/// </summary>
/// <typeparam name="TMessage">The message type the loader loads context for.</typeparam>
/// <typeparam name="TContext">The loaded context type made available through <see cref="IMessageContext{TContext}" />.</typeparam>
/// <remarks>
///     <para>
///         A loader runs at <see cref="PreStage.ContextLoad" />, after the pre-handler stage, so it sees the parsed
///         value a parser published during validation and runs after the shipped pre-handlers, such as the
///         unit-of-work boundary and the hold acquisition. Loading inside the unit of work and under the declared
///         holds is what lets a handler share one transaction and one serialization boundary with the data it reads.
///     </para>
///     <para>
///         The value the loader returns is published on the ambient execution context, where the scoped
///         <see cref="IMessageContext{TContext}" /> carrier hands it to the handlers of this mediation. A handler
///         that reads the context keeps its exact handler signature and takes the carrier through its constructor.
///     </para>
///     <para>
///         A loader cannot stop the pipeline by returning, which is deliberate: deciding whether the work happens
///         belongs to the decision stages. Throwing stops the pipeline and routes to error handlers and fault
///         refusal classification like any other pre-stage fault.
///     </para>
/// </remarks>
public interface IMessageContextLoader<in TMessage, TContext> : IMessageContextLoader
    where TMessage : notnull
{
    /// <summary>
    ///     Loads the context for <paramref name="message" />.
    /// </summary>
    /// <param name="message">The message being mediated.</param>
    /// <param name="cancellationToken">The cancellation token for the mediation.</param>
    /// <returns>The loaded context the handlers of this mediation read through <see cref="IMessageContext{TContext}" />.</returns>
    Task<TContext> LoadAsync(TMessage message, CancellationToken cancellationToken = default);
}
