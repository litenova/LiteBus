using System.Collections;
using System.Collections.Generic;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Messaging;

/// <summary>
///     Read-only collection of lazily resolved handlers for one handler role.
/// </summary>
/// <typeparam name="THandler">The handler service type.</typeparam>
/// <typeparam name="TDescriptor">The handler descriptor type.</typeparam>
public sealed class LazyHandlerCollection<THandler, TDescriptor> : ILazyHandlerCollection<THandler, TDescriptor> where TDescriptor : IHandlerDescriptor
{
    private readonly List<LazyHandler<THandler, TDescriptor>> _list;

    /// <summary>
    ///     Copies the lazy handlers to expose, preserving their enumeration order.
    /// </summary>
    /// <param name="source">Lazy handlers to expose, copied in enumeration order.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="source" /> is <see langword="null" />.</exception>
    public LazyHandlerCollection(IEnumerable<LazyHandler<THandler, TDescriptor>> source)
    {
        _list = new List<LazyHandler<THandler, TDescriptor>>(source);
    }

    /// <inheritdoc />
    public IEnumerator<LazyHandler<THandler, TDescriptor>> GetEnumerator()
    {
        return _list.GetEnumerator();
    }

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    /// <inheritdoc />
    public int Count => _list.Count;
}
