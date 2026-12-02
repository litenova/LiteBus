using System.Collections.Generic;
using LiteBus.Events.Abstractions;

namespace LiteBus.Projections.Abstractions;

/// <summary>
///     Defines a pure stateful projection that loads current read-model rows by key and computes updated rows.
/// </summary>
/// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
/// <typeparam name="TKey">The primary key type of the read model.</typeparam>
/// <typeparam name="TEvent">The event type applied by this projection.</typeparam>
public interface IStatefulProjection<TReadModel, TKey, in TEvent>
    where TReadModel : class
    where TKey : notnull
    where TEvent : IEvent
{
    /// <summary>
    ///     Returns the keys of read-model rows affected by <paramref name="message" />.
    /// </summary>
    /// <param name="message">The event to inspect.</param>
    /// <returns>The distinct keys to load and update.</returns>
    IReadOnlyList<TKey> KeysFor(TEvent message);

    /// <summary>
    ///     Computes the next read-model state for <paramref name="key" /> given its <paramref name="current" /> state.
    /// </summary>
    /// <param name="key">The key being updated.</param>
    /// <param name="current">The current persisted read-model instance, or <see langword="null" /> when absent.</param>
    /// <param name="message">The event being applied.</param>
    /// <returns>
    ///     The updated read-model instance to persist, or <see langword="null" /> to delete the row if it exists.
    /// </returns>
    TReadModel? Apply(TKey key, TReadModel? current, TEvent message);
}
