using System;
using System.Diagnostics;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Pairs a handler with its descriptor and creates the handler instance on first access.
/// </summary>
/// <typeparam name="THandler">The handler type.</typeparam>
/// <typeparam name="TDescriptor">The descriptor type.</typeparam>
/// <remarks>
///     Resolution records the descriptor without creating the handler. The instance is created
///     on first access to <see cref="Handler" />, so handlers that never run are never constructed.
/// </remarks>
[DebuggerDisplay("Handler={Handler}, Descriptor={Descriptor}")]
public struct LazyHandler<THandler, TDescriptor>
{
    /// <summary>
    ///     Lazy factory for the handler instance. Required at construction.
    /// </summary>
    /// <remarks>
    ///     The factory creates the handler on first access to its <c>Value</c> and caches it after that.
    /// </remarks>
    public required Lazy<THandler> Handler { get; init; }

    /// <summary>
    ///     Descriptor recorded for the handler at registration. Required at construction.
    /// </summary>
    /// <remarks>
    ///     Carries the message type, priority, registration sequence, and tags for this handler.
    /// </remarks>
    public required TDescriptor Descriptor { get; init; }
}
