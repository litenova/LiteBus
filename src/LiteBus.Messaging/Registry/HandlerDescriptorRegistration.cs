using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Registry.Descriptors;

namespace LiteBus.Messaging.Registry;

/// <summary>
///     Applies registry metadata to handler descriptors as they are committed.
/// </summary>
internal static class HandlerDescriptorRegistration
{
    /// <summary>
    ///     Returns a copy of the descriptor with the supplied registration sequence.
    /// </summary>
    /// <param name="descriptor">The handler descriptor to annotate.</param>
    /// <param name="registrationSequence">The registration sequence assigned by the message registry.</param>
    /// <returns>The descriptor annotated with <see cref="IHandlerDescriptor.RegistrationSequence" />.</returns>
    public static IHandlerDescriptor WithRegistrationSequence(IHandlerDescriptor descriptor, int registrationSequence)
    {
        return descriptor switch
        {
            MainHandlerDescriptor main => new MainHandlerDescriptor
            {
                MessageType = main.MessageType,
                MessageResultType = main.MessageResultType,
                Priority = main.Priority,
                RegistrationSequence = registrationSequence,
                Tags = main.Tags,
                HandlerType = main.HandlerType,
                ContractType = main.ContractType,
                SubscriberName = main.SubscriberName
            },
            PreStageHandlerDescriptor pre => new PreStageHandlerDescriptor
            {
                MessageType = pre.MessageType,
                Priority = pre.Priority,
                RegistrationSequence = registrationSequence,
                Tags = pre.Tags,
                HandlerType = pre.HandlerType,
                ContractType = pre.ContractType,
                Stage = pre.Stage,
                Dispatch = pre.Dispatch,
                SubscriberName = pre.SubscriberName
            },
            RefusalMapperDescriptor mapper => new RefusalMapperDescriptor
            {
                MessageType = mapper.MessageType,
                MessageResultType = mapper.MessageResultType,
                Priority = mapper.Priority,
                RegistrationSequence = registrationSequence,
                Tags = mapper.Tags,
                HandlerType = mapper.HandlerType,
                ContractType = mapper.ContractType,
                Dispatch = mapper.Dispatch,
                SubscriberName = mapper.SubscriberName
            },
            PostHandlerDescriptor post => new PostHandlerDescriptor
            {
                MessageType = post.MessageType,
                MessageResultType = post.MessageResultType,
                Priority = post.Priority,
                RegistrationSequence = registrationSequence,
                Tags = post.Tags,
                HandlerType = post.HandlerType,
                ContractType = post.ContractType,
                Dispatch = post.Dispatch,
                SubscriberName = post.SubscriberName
            },
            CompletionHandlerDescriptor completion => new CompletionHandlerDescriptor
            {
                MessageType = completion.MessageType,
                MessageResultType = completion.MessageResultType,
                Priority = completion.Priority,
                RegistrationSequence = registrationSequence,
                Tags = completion.Tags,
                HandlerType = completion.HandlerType,
                ContractType = completion.ContractType,
                Dispatch = completion.Dispatch,
                SubscriberName = completion.SubscriberName
            },
            ErrorHandlerDescriptor error => new ErrorHandlerDescriptor
            {
                MessageType = error.MessageType,
                MessageResultType = error.MessageResultType,
                Priority = error.Priority,
                RegistrationSequence = registrationSequence,
                Tags = error.Tags,
                HandlerType = error.HandlerType,
                ContractType = error.ContractType,
                SubscriberName = error.SubscriberName
            },
            _ => descriptor
        };
    }

    /// <summary>
    ///     Returns a copy of the descriptor with the supplied explicit subscriber name.
    /// </summary>
    /// <param name="descriptor">The handler descriptor to annotate.</param>
    /// <param name="subscriberName">The explicit subscriber name passed when the handler type was registered.</param>
    /// <returns>The descriptor carrying <paramref name="subscriberName" />.</returns>
    public static IHandlerDescriptor WithSubscriberName(IHandlerDescriptor descriptor, string subscriberName)
    {
        return descriptor switch
        {
            MainHandlerDescriptor main => new MainHandlerDescriptor
            {
                MessageType = main.MessageType,
                MessageResultType = main.MessageResultType,
                Priority = main.Priority,
                RegistrationSequence = main.RegistrationSequence,
                Tags = main.Tags,
                HandlerType = main.HandlerType,
                ContractType = main.ContractType,
                SubscriberName = subscriberName
            },
            PreStageHandlerDescriptor pre => new PreStageHandlerDescriptor
            {
                MessageType = pre.MessageType,
                Priority = pre.Priority,
                RegistrationSequence = pre.RegistrationSequence,
                Tags = pre.Tags,
                HandlerType = pre.HandlerType,
                ContractType = pre.ContractType,
                Stage = pre.Stage,
                Dispatch = pre.Dispatch,
                SubscriberName = subscriberName
            },
            RefusalMapperDescriptor mapper => new RefusalMapperDescriptor
            {
                MessageType = mapper.MessageType,
                MessageResultType = mapper.MessageResultType,
                Priority = mapper.Priority,
                RegistrationSequence = mapper.RegistrationSequence,
                Tags = mapper.Tags,
                HandlerType = mapper.HandlerType,
                ContractType = mapper.ContractType,
                Dispatch = mapper.Dispatch,
                SubscriberName = subscriberName
            },
            PostHandlerDescriptor post => new PostHandlerDescriptor
            {
                MessageType = post.MessageType,
                MessageResultType = post.MessageResultType,
                Priority = post.Priority,
                RegistrationSequence = post.RegistrationSequence,
                Tags = post.Tags,
                HandlerType = post.HandlerType,
                ContractType = post.ContractType,
                Dispatch = post.Dispatch,
                SubscriberName = subscriberName
            },
            CompletionHandlerDescriptor completion => new CompletionHandlerDescriptor
            {
                MessageType = completion.MessageType,
                MessageResultType = completion.MessageResultType,
                Priority = completion.Priority,
                RegistrationSequence = completion.RegistrationSequence,
                Tags = completion.Tags,
                HandlerType = completion.HandlerType,
                ContractType = completion.ContractType,
                Dispatch = completion.Dispatch,
                SubscriberName = subscriberName
            },
            ErrorHandlerDescriptor error => new ErrorHandlerDescriptor
            {
                MessageType = error.MessageType,
                MessageResultType = error.MessageResultType,
                Priority = error.Priority,
                RegistrationSequence = error.RegistrationSequence,
                Tags = error.Tags,
                HandlerType = error.HandlerType,
                ContractType = error.ContractType,
                SubscriberName = subscriberName
            },
            _ => descriptor
        };
    }
}
