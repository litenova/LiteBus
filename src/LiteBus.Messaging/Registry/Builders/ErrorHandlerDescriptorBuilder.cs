using System;
using System.Collections.Generic;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Extensions;
using LiteBus.Messaging.Registry.Abstractions;
using LiteBus.Messaging.Registry.Descriptors;

namespace LiteBus.Messaging.Registry.Builders;

/// <summary>
///     Discovers <see cref="IErrorHandlerDescriptor" /> instances from error handler types.
/// </summary>
internal sealed class ErrorHandlerDescriptorBuilder : IHandlerDescriptorBuilder
{
    /// <inheritdoc />
    public bool CanBuild(Type type)
    {
        return type.IsAssignableTo(typeof(IMessageErrorHandler));
    }

    /// <inheritdoc />
    public IEnumerable<IHandlerDescriptor> Build(Type handlerType)
    {
        var interfaces = handlerType.GetInterfacesEqualTo(typeof(IMessageErrorHandler<,>));
        var priority = handlerType.GetPriorityFromAttribute();

        foreach (var @interface in interfaces)
        {
            var messageType = @interface.GetGenericArguments()[0];
            var messageResultType = @interface.GetGenericArguments()[1];
            var tags = handlerType.GetTagsFromAttribute();

            yield return new ErrorHandlerDescriptor
            {
                MessageType = messageType.NormalizeMessageRegistrationType(),
                MessageResultType = messageResultType,
                Priority = priority,
                Tags = tags,
                HandlerType = handlerType,
                ContractType = @interface,
                SubscriberName = handlerType.GetSubscriberNameFromAttribute()
            };
        }
    }
}
