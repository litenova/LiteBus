using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Registration metadata for a main handler, including the result type it produces.
/// </summary>
public interface IMainHandlerDescriptor : IHandlerDescriptor
{
    /// <summary>
    ///     Result type produced by this main handler.
    /// </summary>
    Type MessageResultType { get; }
}
