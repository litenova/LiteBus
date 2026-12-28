using System;
using System.Collections.Generic;
using System.Linq;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions.Extensions;
using MessagingEnumerableExtensions = LiteBus.Messaging.Extensions.EnumerableExtensions;

namespace LiteBus.Messaging.Mediator;

/// <inheritdoc cref="IMessageDependencies" />
internal sealed class MessageDependencies : IMessageDependencies
{
    private readonly Func<IHandlerDescriptor, bool> _handlerPredicate;

    private readonly Type _messageType;

    private readonly int _occupiedPreStages;

    private readonly IReadOnlyCollection<string> _tags;

    private readonly Lazy<IReadOnlyList<IFaultRefusalClassifier>> _faultRefusalClassifiers;

    private readonly Lazy<IReadOnlyList<IRefusalExceptionTranslator>> _refusalExceptionTranslators;

    public MessageDependencies(Type messageType,
                               IMessageDescriptor descriptor,
                               IServiceProvider serviceProvider,
                               IEnumerable<string> tags,
                               Func<IHandlerDescriptor, bool> handlerPredicate)
    {
        _messageType = messageType;
        _tags = tags as IReadOnlyCollection<string> ?? tags.ToList();
        _handlerPredicate = handlerPredicate;

        MainHandlers = ResolveHandlers(descriptor.Handlers, handlerType => (IMessageHandler) serviceProvider.GetRequiredService(handlerType));
        IndirectMainHandlers = ResolveHandlers(descriptor.IndirectHandlers, handlerType => (IMessageHandler) serviceProvider.GetRequiredService(handlerType));

        PreStageHandlers = ResolveHandlers(descriptor.PreStageHandlers, handlerType => (IMessagePreStageHandler) serviceProvider.GetRequiredService(handlerType));
        IndirectPreStageHandlers = ResolveHandlers(descriptor.IndirectPreStageHandlers, handlerType => (IMessagePreStageHandler) serviceProvider.GetRequiredService(handlerType));

        PostHandlers = ResolveHandlers(descriptor.PostHandlers, handlerType => (IMessagePostHandler) serviceProvider.GetRequiredService(handlerType));
        IndirectPostHandlers = ResolveHandlers(descriptor.IndirectPostHandlers, handlerType => (IMessagePostHandler) serviceProvider.GetRequiredService(handlerType));

        ErrorHandlers = ResolveHandlers(descriptor.ErrorHandlers, handlerType => (IMessageErrorHandler) serviceProvider.GetRequiredService(handlerType));
        IndirectErrorHandlers = ResolveHandlers(descriptor.IndirectErrorHandlers, handlerType => (IMessageErrorHandler) serviceProvider.GetRequiredService(handlerType));

        // The completion stage orders by priority alone, so the two descriptor sets are resolved as one collection
        // rather than kept apart the way every wrapping role keeps them apart.
        CompletionHandlers = ResolveHandlers(
            descriptor.CompletionHandlers.Concat(descriptor.IndirectCompletionHandlers),
            handlerType => (IMessageCompletionHandler) serviceProvider.GetRequiredService(handlerType));
        RefusalMappers = ResolveHandlers(descriptor.RefusalMappers, handlerType => (IMessageRefusalMapper) serviceProvider.GetRequiredService(handlerType));
        IndirectRefusalMappers = ResolveHandlers(descriptor.IndirectRefusalMappers, handlerType => (IMessageRefusalMapper) serviceProvider.GetRequiredService(handlerType));
        _faultRefusalClassifiers = new Lazy<IReadOnlyList<IFaultRefusalClassifier>>(
            () => ResolveFaultRefusalClassifiers(serviceProvider));
        _refusalExceptionTranslators = new Lazy<IReadOnlyList<IRefusalExceptionTranslator>>(
            () => ResolveRefusalExceptionTranslators(serviceProvider));
        _occupiedPreStages = ComputeOccupiedPreStages(PreStageHandlers, IndirectPreStageHandlers);
    }

    /// <inheritdoc />
    public ILazyHandlerCollection<IMessageHandler, IMainHandlerDescriptor> MainHandlers { get; }

    /// <inheritdoc />
    public ILazyHandlerCollection<IMessageHandler, IMainHandlerDescriptor> IndirectMainHandlers { get; }

    /// <inheritdoc />
    public ILazyHandlerCollection<IMessagePreStageHandler, IPreStageHandlerDescriptor> PreStageHandlers { get; }

    /// <inheritdoc />
    public ILazyHandlerCollection<IMessagePreStageHandler, IPreStageHandlerDescriptor> IndirectPreStageHandlers { get; }

    /// <inheritdoc />
    public ILazyHandlerCollection<IMessagePostHandler, IPostHandlerDescriptor> PostHandlers { get; }

    /// <inheritdoc />
    public ILazyHandlerCollection<IMessagePostHandler, IPostHandlerDescriptor> IndirectPostHandlers { get; }

    /// <inheritdoc />
    public ILazyHandlerCollection<IMessageErrorHandler, IErrorHandlerDescriptor> ErrorHandlers { get; }

    /// <inheritdoc />
    public ILazyHandlerCollection<IMessageErrorHandler, IErrorHandlerDescriptor> IndirectErrorHandlers { get; }

    /// <inheritdoc />
    public ILazyHandlerCollection<IMessageCompletionHandler, ICompletionHandlerDescriptor> CompletionHandlers { get; }

    /// <inheritdoc />
    public ILazyHandlerCollection<IMessageRefusalMapper, IRefusalMapperDescriptor> RefusalMappers { get; }

    /// <inheritdoc />
    public ILazyHandlerCollection<IMessageRefusalMapper, IRefusalMapperDescriptor> IndirectRefusalMappers { get; }

    /// <inheritdoc />
    public IReadOnlyList<IFaultRefusalClassifier> FaultRefusalClassifiers => _faultRefusalClassifiers.Value;

    /// <inheritdoc />
    public IReadOnlyList<IRefusalExceptionTranslator> RefusalExceptionTranslators => _refusalExceptionTranslators.Value;

    /// <inheritdoc />
    public bool HasPreStageHandlers(PreStage stage)
    {
        return (_occupiedPreStages & (1 << (int) stage)) != 0;
    }

    private static int ComputeOccupiedPreStages(
        ILazyHandlerCollection<IMessagePreStageHandler, IPreStageHandlerDescriptor> preHandlers,
        ILazyHandlerCollection<IMessagePreStageHandler, IPreStageHandlerDescriptor> indirectPreHandlers)
    {
        var mask = 0;

        foreach (var preHandler in preHandlers)
        {
            mask |= 1 << (int) preHandler.Descriptor.Stage;
        }

        foreach (var preHandler in indirectPreHandlers)
        {
            mask |= 1 << (int) preHandler.Descriptor.Stage;
        }

        return mask;
    }

    /// <summary>
    ///     Resolves the registered fault refusal classifiers from the dispatch scope.
    /// </summary>
    /// <param name="serviceProvider">The service provider handlers resolve from.</param>
    /// <returns>The registered classifiers in registration order, or an empty list when there are none.</returns>
    /// <remarks>
    ///     The collection resolves first, because that is how the messaging module registers classifiers. A single
    ///     classifier registered directly against the service type is honored as a one-item collection, so a host
    ///     that wires one by hand without the module builder still classifies.
    /// </remarks>
    private static IFaultRefusalClassifier[] ResolveFaultRefusalClassifiers(IServiceProvider serviceProvider)
    {
        if (serviceProvider.GetService(typeof(IEnumerable<IFaultRefusalClassifier>)) is IEnumerable<IFaultRefusalClassifier> classifiers)
        {
            return classifiers.ToArray();
        }

        if (serviceProvider.GetService(typeof(IFaultRefusalClassifier)) is IFaultRefusalClassifier classifier)
        {
            return [classifier];
        }

        return [];
    }

    /// <summary>
    ///     Resolves the registered refusal exception translators from the dispatch scope.
    /// </summary>
    /// <param name="serviceProvider">The service provider handlers resolve from.</param>
    /// <returns>The registered translators in registration order, or an empty list when there are none.</returns>
    /// <remarks>
    ///     The collection resolves first, because that is how the messaging module registers translators. A single
    ///     translator registered directly against the service type is honored as a one-item collection, so a host
    ///     that wires one by hand without the module builder still translates.
    /// </remarks>
    private static IRefusalExceptionTranslator[] ResolveRefusalExceptionTranslators(IServiceProvider serviceProvider)
    {
        if (serviceProvider.GetService(typeof(IEnumerable<IRefusalExceptionTranslator>)) is IEnumerable<IRefusalExceptionTranslator> translators)
        {
            return translators.ToArray();
        }

        if (serviceProvider.GetService(typeof(IRefusalExceptionTranslator)) is IRefusalExceptionTranslator translator)
        {
            return [translator];
        }

        return [];
    }

    /// <summary>
    ///     Resolves handlers from the provided descriptors and a handler resolution function.
    /// </summary>
    /// <typeparam name="THandler">The handler contract type to resolve.</typeparam>
    /// <typeparam name="TDescriptor">The descriptor type that supplies handler metadata.</typeparam>
    /// <param name="descriptors">The handler descriptors to filter, order, and resolve.</param>
    /// <param name="resolveFunc">The function that resolves a handler instance from its service type.</param>
    /// <returns>A lazy read-only collection of resolved handlers and their descriptors.</returns>
    /// <remarks>
    ///     Mediation tags use independent (OR) matching: a tagged handler participates when it shares at least one tag
    ///     with the active mediation tags. Untagged handlers always participate. When more than one main handler remains
    ///     after filtering, <see cref="MultipleHandlerFoundException" /> is thrown during handler resolution.
    /// </remarks>
    private ILazyHandlerCollection<THandler, TDescriptor> ResolveHandlers<THandler, TDescriptor>(
        IEnumerable<TDescriptor> descriptors,
        Func<Type, THandler> resolveFunc) where TDescriptor : IHandlerDescriptor
    {
        return MessagingEnumerableExtensions.ToLazyReadOnlyCollection(descriptors
            .Where(d => _handlerPredicate(d))
            .Where(d => d.Tags.Count == 0 || d.Tags.Intersect(_tags).Any())
            .Where(d => AppliesToMessage(d))
            .OrderBy(d => d.Priority)
            .ThenBy(d => d.RegistrationSequence)
            .Select(d => new LazyHandler<THandler, TDescriptor>
            {
                Handler = new Lazy<THandler>(() => resolveFunc(GetHandlerType(d))),
                Descriptor = d
            }));
    }

    private bool AppliesToMessage(IHandlerDescriptor descriptor)
    {
        return !RuntimeHandlerBinder.IsOpen(descriptor) ||
               RuntimeHandlerBinder.TryClose(descriptor, _messageType) is not null;
    }

    private Type GetHandlerType(IHandlerDescriptor descriptor)
    {
        return RuntimeHandlerBinder.IsOpen(descriptor)
            ? RuntimeHandlerBinder.Close(descriptor, _messageType).HandlerType
            : descriptor.HandlerType;
    }
}
