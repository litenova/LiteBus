namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     States the element type a streaming message produces, in a form the mediator and registry can read without
///     knowing the axis.
/// </summary>
/// <typeparam name="TMessageResult">The type of elements in the stream the message produces.</typeparam>
/// <remarks>
///     <para>
///         <c>IStreamQuery&lt;TQueryResult&gt;</c> derives from this contract, and custom streaming messages mediated
///         directly through <see cref="IMessageMediator.StreamAsync{TMessageResult}" /> implement it to declare their
///         element type.
///     </para>
///     <para>
///         Because this interface derives from <see cref="IProducesResult{TMessageResult}" />, open generic pipeline
///         handlers and registry rules that inspect the declared result type continue to recognize streaming messages
///         uniformly.
///     </para>
/// </remarks>
public interface IStreamMessage<out TMessageResult> : IProducesResult<TMessageResult>;
