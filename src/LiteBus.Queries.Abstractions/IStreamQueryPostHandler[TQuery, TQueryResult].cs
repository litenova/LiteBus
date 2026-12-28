using System.Collections.Generic;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Runs after a stream query of type <typeparamref name="TQuery" /> has been fully enumerated, with access to the
///     result stream object.
/// </summary>
/// <typeparam name="TQuery">The stream query type this post-handler runs for.</typeparam>
/// <typeparam name="TQueryResult">The element type of the result stream.</typeparam>
/// <remarks>
///     The result stream has already been consumed when this handler runs. Do not enumerate it again unless the
///     underlying implementation supports a second enumeration. Pass data from the stream handler to this handler through
///     <see cref="IExecutionContext.Items" /> instead.
/// </remarks>
public interface IStreamQueryPostHandler<in TQuery, in TQueryResult> :
                                                                       IMessagePostHandler<TQuery, IAsyncEnumerable<TQueryResult>>
    where TQuery : IStreamQuery<TQueryResult>;
