using System.Collections.Generic;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Exposes a read-only collection of lazily created handlers, each with its descriptor.
/// </summary>
/// <typeparam name="THandler">The handler type of each entry in the collection.</typeparam>
/// <typeparam name="TDescriptor">The descriptor type of each entry in the collection.</typeparam>
/// <remarks>
///     Each entry is a <see cref="LazyHandler{THandler, TDescriptor}" />. The handler instance is
///     created on first access to its <c>Handler.Value</c>, not when this collection is resolved.
/// </remarks>
public interface ILazyHandlerCollection<THandler, TDescriptor> : IReadOnlyCollection<LazyHandler<THandler, TDescriptor>>
    where TDescriptor : IHandlerDescriptor;
