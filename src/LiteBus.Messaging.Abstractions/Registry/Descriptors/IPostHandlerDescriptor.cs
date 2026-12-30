using System;
using System.ComponentModel;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Registration metadata for a post-handler that runs after the main handler.
/// </summary>
public interface IPostHandlerDescriptor : IHandlerDescriptor
{
    /// <summary>
    ///     Result type produced by the main handler this post-handler follows.
    /// </summary>
    Type MessageResultType { get; }

    /// <summary>
    ///     Dispatch bound to <see cref="IHandlerDescriptor.ContractType" /> at registration. Framework hook.
    /// </summary>
    /// <remarks>
    ///     <see langword="null" /> when the contract was still open at registration, as for a handler
    ///     registered for a generic message. The pipeline binds those on first dispatch.
    /// </remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    PipelineDispatch? Dispatch { get; }
}
