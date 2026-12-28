using System.Collections.Generic;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Groups the handler collections for one message type by pipeline stage.
/// </summary>
/// <remarks>
///     Each stage exposes direct handlers, registered for this type, and indirect handlers,
///     registered for a base type or interface this type implements.
/// </remarks>
public interface IMessageDependencies
{
    /// <summary>
    ///     Main handlers registered for this exact message type, created on first use.
    /// </summary>
    ILazyHandlerCollection<IMessageHandler, IMainHandlerDescriptor> MainHandlers { get; }

    /// <summary>
    ///     Main handlers registered for a base type or interface this message type implements.
    /// </summary>
    ILazyHandlerCollection<IMessageHandler, IMainHandlerDescriptor> IndirectMainHandlers { get; }

    /// <summary>
    ///     Pre-stage handlers registered for this exact message type, across all pre-stage roles:
    ///     guards, validators, shortcuts, and pre-handlers.
    /// </summary>
    /// <value>
    ///     Direct pre-stage handlers, ordered once by priority. Read
    ///     <see cref="IPreStageHandlerDescriptor.Stage" /> to tell which role a handler plays.
    /// </value>
    ILazyHandlerCollection<IMessagePreStageHandler, IPreStageHandlerDescriptor> PreStageHandlers { get; }

    /// <summary>
    ///     Pre-stage handlers registered for a base type or interface this message type implements,
    ///     such as a guard covering every command.
    /// </summary>
    /// <value>
    ///     Indirect pre-stage handlers. Within each stage these run before the direct ones, so a
    ///     cross-cutting handler wraps a message-specific one.
    /// </value>
    ILazyHandlerCollection<IMessagePreStageHandler, IPreStageHandlerDescriptor> IndirectPreStageHandlers { get; }

    /// <summary>
    ///     Post-handlers registered for this exact message type. They run after the main handler.
    /// </summary>
    ILazyHandlerCollection<IMessagePostHandler, IPostHandlerDescriptor> PostHandlers { get; }

    /// <summary>
    ///     Post-handlers registered for a base type or interface this message type implements.
    /// </summary>
    ILazyHandlerCollection<IMessagePostHandler, IPostHandlerDescriptor> IndirectPostHandlers { get; }

    /// <summary>
    ///     Error handlers registered for this exact message type. They run on an unhandled fault.
    /// </summary>
    ILazyHandlerCollection<IMessageErrorHandler, IErrorHandlerDescriptor> ErrorHandlers { get; }

    /// <summary>
    ///     Error handlers registered for a base type or interface this message type implements.
    /// </summary>
    ILazyHandlerCollection<IMessageErrorHandler, IErrorHandlerDescriptor> IndirectErrorHandlers { get; }

    /// <summary>
    ///     Reports whether any handler is registered for <paramref name="stage" />.
    /// </summary>
    /// <param name="stage">Pre-stage whose handlers are being checked.</param>
    /// <returns>
    ///     <see langword="true" /> when at least one direct or indirect handler runs in that stage.
    /// </returns>
    /// <remarks>
    ///     Lets the pipeline skip a stage without enumerating handlers. The default implementation scans
    ///     both pre-stage collections. LiteBus answers from a mask computed once at resolution.
    /// </remarks>
    bool HasPreStageHandlers(PreStage stage)
    {
        foreach (var handler in PreStageHandlers)
        {
            if (handler.Descriptor.Stage == stage)
            {
                return true;
            }
        }

        foreach (var handler in IndirectPreStageHandlers)
        {
            if (handler.Descriptor.Stage == stage)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Refusal mappers registered for this exact message type.
    /// </summary>
    ILazyHandlerCollection<IMessageRefusalMapper, IRefusalMapperDescriptor> RefusalMappers { get; }

    /// <summary>
    ///     Refusal mappers registered for a base type or interface this message type implements.
    /// </summary>
    ILazyHandlerCollection<IMessageRefusalMapper, IRefusalMapperDescriptor> IndirectRefusalMappers { get; }

    /// <summary>
    ///     Fault refusal classifiers consulted when a stage raises a recoverable fault, in registration order.
    /// </summary>
    /// <value>
    ///     Classifiers in order, first match wins. Empty when none are registered.
    /// </value>
    /// <remarks>
    ///     The default implementation returns an empty list. LiteBus resolves registered classifiers
    ///     from the dispatch scope.
    /// </remarks>
    IReadOnlyList<IFaultRefusalClassifier> FaultRefusalClassifiers => [];

    /// <summary>
    ///     Refusal exception translators consulted for a fault no classifier recognized, in registration order.
    /// </summary>
    /// <value>
    ///     Translators in order, first match wins. Empty when none are registered.
    /// </value>
    /// <remarks>
    ///     The default implementation returns an empty list. LiteBus resolves registered translators
    ///     from the dispatch scope.
    /// </remarks>
    IReadOnlyList<IRefusalExceptionTranslator> RefusalExceptionTranslators => [];

    /// <summary>
    ///     Every completion handler that observes this message type. They run once, when mediation ends,
    ///     on every outcome path.
    /// </summary>
    /// <value>
    ///     Completion handlers in the order they run.
    /// </value>
    /// <remarks>
    ///     Direct and indirect completion handlers share one collection. <see cref="HandlerPriorityAttribute" />
    ///     orders across both scopes, with <see cref="IHandlerDescriptor.RegistrationSequence" /> breaking
    ///     ties, so priority alone decides the order.
    /// </remarks>
    ILazyHandlerCollection<IMessageCompletionHandler, ICompletionHandlerDescriptor> CompletionHandlers { get; }
}
