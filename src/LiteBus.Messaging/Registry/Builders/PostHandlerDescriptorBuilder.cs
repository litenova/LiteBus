using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Extensions;
using LiteBus.Messaging.Registry.Abstractions;
using LiteBus.Messaging.Registry.Descriptors;

namespace LiteBus.Messaging.Registry.Builders;

/// <summary>
///     Discovers <see cref="IPostHandlerDescriptor" /> instances from post-handler types.
/// </summary>
/// <example>
///     <code><![CDATA[
/// var descriptors = new PostHandlerDescriptorBuilder().Build(typeof(PublishOrderPlacedHandler));
/// ]]></code>
/// </example>
public sealed class PostHandlerDescriptorBuilder : IHandlerDescriptorBuilder
{
    /// <inheritdoc />
    public bool CanBuild(Type type)
    {
        return type.IsAssignableTo(typeof(IMessagePostHandler));
    }

    /// <inheritdoc />
    [RequiresUnreferencedCode("Pipeline dispatch closes handler contracts over registered message types.")]
    public IEnumerable<IHandlerDescriptor> Build(Type type)
    {
        // The contracts come from PipelineContracts so that this builder and the dispatch it records cannot disagree
        // about what a post-handler is.
        var interfaces = PipelineContracts.ContractDefinitions(PipelineFamily.PostHandler)
            .SelectMany(type.GetInterfacesEqualTo);
        var priority = type.GetPriorityFromAttribute();
        var tags = type.GetTagsFromAttribute();

        foreach (var @interface in interfaces)
        {
            var messageType = @interface.GetGenericArguments()[0];
            var messageResultType = @interface.GetGenericArguments()[1];

            yield return new PostHandlerDescriptor
            {
                MessageType = messageType.NormalizeMessageRegistrationType(),
                MessageResultType = messageResultType,
                Priority = priority,
                Tags = tags,
                HandlerType = type,
                ContractType = @interface,
                Dispatch = PipelineDispatch.For(@interface),
                SubscriberName = type.GetSubscriberNameFromAttribute()
            };
        }
    }
}
