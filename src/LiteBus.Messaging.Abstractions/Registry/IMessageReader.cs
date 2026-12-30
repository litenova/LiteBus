using System;
using System.Collections.Generic;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Looks up message descriptors for the mediator and resolve strategies at runtime.
/// </summary>
/// <remarks>
///     <see cref="Find" /> answers by exact type in O(1). Enumeration supports assignability-based
///     fallback resolution by resolve strategies.
/// </remarks>
public interface IMessageReader : IEnumerable<IMessageDescriptor>
{
    /// <summary>
    ///     Every registered handler descriptor, in registration order.
    /// </summary>
    IReadOnlyList<IHandlerDescriptor> Handlers { get; }

    /// <summary>
    ///     Number of committed message descriptors in the registry.
    /// </summary>
    int Count { get; }

    /// <summary>
    ///     Registered open generic handlers and the concrete message types each one was closed over.
    /// </summary>
    /// <value>
    ///     One entry per open generic handler. The default implementation returns an empty dictionary.
    /// </value>
    /// <remarks>
    ///     Composition reports these entries in the startup log. An open generic handler from an assembly
    ///     scan adds a pipeline stage to every message it fits, so its closures are named explicitly.
    /// </remarks>
    IReadOnlyDictionary<Type, IReadOnlyCollection<Type>> OpenGenericClosures =>
        new Dictionary<Type, IReadOnlyCollection<Type>>();

    /// <summary>
    ///     Open generic handler types that arrived through an assembly scan and were not named in composition.
    /// </summary>
    /// <value>
    ///     Scanned handler types. The default implementation returns an empty collection.
    /// </value>
    /// <remarks>
    ///     Read by <c>RequireExplicitOpenGenerics</c>. A handler that was also named by a registration
    ///     line is absent, in either order.
    /// </remarks>
    IReadOnlyCollection<Type> ScannedOpenGenericHandlers => [];

    /// <summary>
    ///     Descriptor for <paramref name="messageType" /> by exact type match.
    /// </summary>
    /// <param name="messageType">
    ///     Message type to resolve, normalized to its generic type definition when generic.
    /// </param>
    /// <returns>
    ///     Registered descriptor for the type, or <see langword="null" /> when none is registered.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="messageType" /> is <see langword="null" />.
    /// </exception>
    IMessageDescriptor? Find(Type messageType);
}
