using System;
using System.Collections.Generic;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Records one message type and every handler that applies to it.
/// </summary>
/// <remarks>
///     Handlers split into direct, registered for this exact type, and indirect, registered for a base
///     type or interface this type implements. Each stage exposes both collections.
/// </remarks>
public interface IMessageDescriptor
{
    /// <summary>
    ///     Message type this descriptor covers. A generic message type is its type definition.
    /// </summary>
    Type MessageType { get; }

    /// <summary>
    ///     Whether this descriptor covers a generic message type definition.
    /// </summary>
    /// <remarks>
    ///     Handlers registered for a generic message close over the runtime type on first dispatch.
    /// </remarks>
    bool IsGeneric { get; }

    /// <summary>
    ///     Declarative metadata resolved for this message type at registration.
    /// </summary>
    /// <remarks>
    ///     Populated once from attributes on the type and from message definitions. Pipeline stages
    ///     read it on every dispatch instead of reflecting over the message again.
    /// </remarks>
    IMessageMetadata Metadata { get; }

    /// <summary>
    ///     Main handlers registered for this exact message type.
    /// </summary>
    IReadOnlyCollection<IMainHandlerDescriptor> Handlers { get; }

    /// <summary>
    ///     Main handlers registered for a base type or interface this message type implements.
    /// </summary>
    IReadOnlyCollection<IMainHandlerDescriptor> IndirectHandlers { get; }

    /// <summary>
    ///     Post-handlers registered for this exact message type.
    /// </summary>
    IReadOnlyCollection<IPostHandlerDescriptor> PostHandlers { get; }

    /// <summary>
    ///     Post-handlers registered for a base type or interface this message type implements.
    /// </summary>
    IReadOnlyCollection<IPostHandlerDescriptor> IndirectPostHandlers { get; }

    /// <summary>
    ///     Pre-stage handlers registered for this exact message type, across all pre-stage roles.
    /// </summary>
    /// <remarks>
    ///     Guards, validators, shortcuts, and pre-handlers share this collection. Read
    ///     <see cref="IPreStageHandlerDescriptor.Stage" /> to tell which role each handler plays.
    /// </remarks>
    IReadOnlyCollection<IPreStageHandlerDescriptor> PreStageHandlers { get; }

    /// <summary>
    ///     Pre-stage handlers registered for a base type or interface this message type implements.
    /// </summary>
    IReadOnlyCollection<IPreStageHandlerDescriptor> IndirectPreStageHandlers { get; }

    /// <summary>
    ///     Completion handlers registered for this exact message type.
    /// </summary>
    IReadOnlyCollection<ICompletionHandlerDescriptor> CompletionHandlers { get; }

    /// <summary>
    ///     Completion handlers registered for a base type or interface this message type implements.
    /// </summary>
    IReadOnlyCollection<ICompletionHandlerDescriptor> IndirectCompletionHandlers { get; }

    /// <summary>
    ///     Error handlers registered for this exact message type.
    /// </summary>
    IReadOnlyCollection<IErrorHandlerDescriptor> ErrorHandlers { get; }

    /// <summary>
    ///     Error handlers registered for a base type or interface this message type implements.
    /// </summary>
    IReadOnlyCollection<IErrorHandlerDescriptor> IndirectErrorHandlers { get; }

    /// <summary>
    ///     Refusal mappers registered for this exact message type.
    /// </summary>
    /// <remarks>
    ///     A mapper here wins over one registered for a base type or interface.
    /// </remarks>
    IReadOnlyCollection<IRefusalMapperDescriptor> RefusalMappers { get; }

    /// <summary>
    ///     Refusal mappers registered for a base type or interface this message type implements.
    /// </summary>
    /// <remarks>
    ///     Application-wide mappers land here, such as one registered for <c>ICommand</c> that turns
    ///     every refusal into a failed result object.
    /// </remarks>
    IReadOnlyCollection<IRefusalMapperDescriptor> IndirectRefusalMappers { get; }
}
