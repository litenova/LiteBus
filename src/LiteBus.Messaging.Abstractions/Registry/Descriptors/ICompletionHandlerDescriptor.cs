using System;
using System.ComponentModel;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Registration metadata for a completion handler that observes how a mediation ended.
/// </summary>
public interface ICompletionHandlerDescriptor : IHandlerDescriptor
{
    /// <summary>
    ///     Result type named by the contract this handler was registered under.
    /// </summary>
    /// <value>
    ///     The result type, or <see langword="null" /> when the contract names none and the handler
    ///     observes the message without its result.
    /// </value>
    Type? MessageResultType { get; }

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
