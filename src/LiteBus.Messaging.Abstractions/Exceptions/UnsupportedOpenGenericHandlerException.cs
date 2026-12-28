using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Thrown when an open generic handler has a shape LiteBus cannot close for concrete messages.
/// </summary>
/// <remarks>
///     LiteBus closes an open generic handler with one generic parameter, binding the message type, or two,
///     binding the message type and the result type the message declares. Any other arity is rejected.
/// </remarks>
[Serializable]
public sealed class UnsupportedOpenGenericHandlerException : Exception
{
    /// <summary>
    ///     Creates the exception for an open generic handler with an unsupported arity.
    /// </summary>
    /// <param name="handlerType">The open generic handler type.</param>
    /// <param name="genericParameterCount">The number of generic parameters declared by the handler type.</param>
    public UnsupportedOpenGenericHandlerException(Type handlerType, int genericParameterCount)
        : base(
            $"Open generic handler type '{handlerType.FullName ?? handlerType.Name}' declares {genericParameterCount} generic "
            + "parameters. LiteBus closes one, binding the message type, or two, binding the message type and the "
            + "result type the message declares. Any other arity has nothing to bind to.")
    {
        HandlerType = handlerType;
        GenericParameterCount = genericParameterCount;
    }

    /// <summary>
    ///     Gets the unsupported handler type.
    /// </summary>
    /// <value>The open generic handler type with the unsupported arity.</value>
    public Type HandlerType { get; }

    /// <summary>
    ///     Gets the number of generic parameters declared by the handler type.
    /// </summary>
    /// <value>The number of generic parameters declared by the handler type.</value>
    public int GenericParameterCount { get; }
}
