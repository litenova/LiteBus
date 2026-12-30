using System.ComponentModel;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Registration metadata for a pre-stage handler, including the decision stage that runs it.
/// </summary>
public interface IPreStageHandlerDescriptor : IHandlerDescriptor
{
    /// <summary>
    ///     Decision stage that runs this handler: guard, validator, shortcut, context load, or pre-handler.
    /// </summary>
    /// <remarks>
    ///     The stage comes from the registered contract, so it is known for a handler registered for a generic
    ///     message even before its dispatch can be bound to a runtime message type.
    /// </remarks>
    PreStage Stage { get; }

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
