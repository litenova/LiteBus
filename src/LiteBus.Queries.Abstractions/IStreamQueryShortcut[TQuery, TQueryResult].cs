using System.Collections.Generic;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Answers a stream query of type <typeparamref name="TQuery" /> without running its handler.
/// </summary>
/// <typeparam name="TQuery">The stream query type this shortcut runs for.</typeparam>
/// <typeparam name="TQueryResult">The element type of the stream the query produces.</typeparam>
/// <remarks>
///     The value a stream query produces is the stream itself, so the answer is typed over
///     <see cref="IAsyncEnumerable{TQueryResult}" />, and answering yields that stream instead of the handler stream.
///     Answering with <c>AsyncEnumerable.Empty&lt;TQueryResult&gt;()</c> makes the caller enumerate nothing.
/// </remarks>
public interface IStreamQueryShortcut<in TQuery, TQueryResult>
    : IMessageShortcut<TQuery, IAsyncEnumerable<TQueryResult>>
    where TQuery : IStreamQuery<TQueryResult>;
