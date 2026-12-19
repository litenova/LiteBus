using System;
using System.Collections.Generic;
using System.Linq;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Messaging.ContextLoading;

/// <summary>
///     Fails composition when a registered handler requests a loaded context with no unambiguous loader.
/// </summary>
/// <remarks>
///     <para>
///         A handler takes its loaded context through <see cref="IMessageContext{TContext}" /> while keeping its
///         exact handler signature, so the registry never sees the dependency: the constructor parameter is the
///         only record of it. The startup check reads those parameters back and requires exactly one
///         <see cref="IMessageContextLoader{TMessage, TContext}" /> registered for the handler's message type per
///         requested context. Zero means the handler would fail on first read; two means two loaders would publish
///         and the last one to run would win.
///     </para>
///     <para>
///         It runs after every module has been built, because the messages a loader covers are registered by
///         modules that build after the messaging module. Every offender is named, because a team adopting
///         context loading meets several at once and fixing them one restart at a time would make the feature
///         unusable.
///     </para>
///     <para>
///         Context types compare exactly when closed: a handler requesting <c>Loaded&lt;string&gt;</c> matches
///         only a loader producing <c>Loaded&lt;string&gt;</c>, never one producing <c>Loaded&lt;int&gt;</c>. An
///         open generic request such as <c>IMessageContext&lt;Loaded&lt;T&gt;&gt;</c> compares by generic type
///         definition, so it matches an open generic loader producing the same shape; the two close over the same
///         runtime message, which is what makes them the same slot.
///     </para>
/// </remarks>
internal static class MessageContextCompositionValidator
{
    /// <summary>
    ///     The open generic contract a loader registers under, read from each pre-stage descriptor.
    /// </summary>
    private static readonly Type LoaderContractDefinition = typeof(IMessageContextLoader<,>);

    /// <summary>
    ///     The open generic contract a handler requests, read from each handler constructor.
    /// </summary>
    private static readonly Type MessageContextContractDefinition = typeof(IMessageContext<>);

    /// <summary>
    ///     Verifies that every loaded context a registered handler requests has exactly one matching loader.
    /// </summary>
    /// <param name="reader">The registry holding every registered message descriptor.</param>
    /// <exception cref="ArgumentNullException"><paramref name="reader" /> is <see langword="null" />.</exception>
    /// <exception cref="PipelineContractException">
    ///     One or more handlers request a loaded context with zero or several matching loaders. The message names
    ///     every offender with its message type and the loaders that matched.
    /// </exception>
    public static void Validate(IMessageReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var offenders = new List<string>();

        foreach (var descriptor in reader.OrderBy(static entry => entry.MessageType.FullName, StringComparer.Ordinal))
        {
            if (descriptor.MessageType.IsAbstract)
            {
                continue;
            }

            foreach (var requested in RequestedContextTypes(descriptor).OrderBy(static type => type.FullName, StringComparer.Ordinal))
            {
                var matches = MatchingLoaders(descriptor, requested).ToList();

                if (matches.Count != 1)
                {
                    offenders.Add(BuildOffender(descriptor, requested, matches));
                }
            }
        }

        if (offenders.Count > 0)
        {
            throw new PipelineContractException(
                "One or more registered handlers request a loaded context with no unambiguous loader. Every "
                + "'IMessageContext<TContext>' a handler injects needs exactly one 'IMessageContextLoader<TMessage, TContext>' "
                + "registered for that handler's message type:"
                + Environment.NewLine
                + string.Join(Environment.NewLine, offenders));
        }
    }

    /// <summary>
    ///     Collects every loaded context type the handlers of one message request through their constructors.
    /// </summary>
    /// <param name="descriptor">The message descriptor whose handlers are inspected.</param>
    /// <returns>The distinct requested context types.</returns>
    /// <remarks>
    ///     Every role is inspected, not only the main handler: a post-handler or completion handler observing the
    ///     loaded context needs the same loader the main handler does. The loader runs in the context-load stage
    ///     either way, so no role imposes an ordering the stage cannot honor; error handlers are included for the
    ///     same existence reason even though a fault may precede the load.
    /// </remarks>
    private static HashSet<Type> RequestedContextTypes(IMessageDescriptor descriptor)
    {
        var requested = new HashSet<Type>();

        foreach (var handler in AllHandlers(descriptor))
        {
            foreach (var constructor in handler.HandlerType.GetConstructors())
            {
                foreach (var parameter in constructor.GetParameters())
                {
                    if (IsMessageContextRequest(parameter.ParameterType, out var context))
                    {
                        requested.Add(NormalizeContextType(context));
                    }
                }
            }
        }

        return requested;
    }

    /// <summary>
    ///     Enumerates every handler descriptor linked to a message, across all roles and both specificity levels.
    /// </summary>
    /// <param name="descriptor">The message descriptor whose handlers are enumerated.</param>
    /// <returns>Every handler that may run for the message.</returns>
    private static IEnumerable<IHandlerDescriptor> AllHandlers(IMessageDescriptor descriptor)
    {
        return ((IEnumerable<IHandlerDescriptor>) descriptor.Handlers)
            .Concat(descriptor.IndirectHandlers)
            .Concat(descriptor.PreStageHandlers)
            .Concat(descriptor.IndirectPreStageHandlers)
            .Concat(descriptor.PostHandlers)
            .Concat(descriptor.IndirectPostHandlers)
            .Concat(descriptor.ErrorHandlers)
            .Concat(descriptor.IndirectErrorHandlers)
            .Concat(descriptor.CompletionHandlers)
            .Concat(descriptor.IndirectCompletionHandlers)
            .Concat(descriptor.RefusalMappers)
            .Concat(descriptor.IndirectRefusalMappers);
    }

    /// <summary>
    ///     Determines whether a constructor parameter requests a loaded context.
    /// </summary>
    /// <param name="parameterType">The constructor parameter type to test.</param>
    /// <param name="context">When this method returns <see langword="true" />, the requested context type.</param>
    /// <returns><see langword="true" /> when the parameter is an <see cref="IMessageContext{TContext}" />.</returns>
    private static bool IsMessageContextRequest(Type parameterType, out Type context)
    {
        if (parameterType.IsGenericType
            && parameterType.GetGenericTypeDefinition() == MessageContextContractDefinition)
        {
            context = parameterType.GetGenericArguments()[0];
            return true;
        }

        context = null!;
        return false;
    }

    /// <summary>
    ///     Normalizes a context type so the same open generic shape compares equal with different type arguments.
    /// </summary>
    /// <param name="context">The context type to normalize.</param>
    /// <returns>
    ///     The generic type definition for a type carrying generic parameters, otherwise the type itself.
    /// </returns>
    /// <remarks>
    ///     Closed generic types keep their type arguments, so <c>Loaded&lt;string&gt;</c> and <c>Loaded&lt;int&gt;</c>
    ///     stay different slots; only a type that still carries generic parameters compares by definition.
    /// </remarks>
    private static Type NormalizeContextType(Type context)
    {
        return context.ContainsGenericParameters && context.IsGenericType
            ? context.GetGenericTypeDefinition()
            : context;
    }

    /// <summary>
    ///     Finds the loaders linked to a message that produce a requested context type.
    /// </summary>
    /// <param name="descriptor">The message descriptor carrying the linked loader descriptors.</param>
    /// <param name="requested">The normalized requested context type.</param>
    /// <returns>The loader descriptors producing that context for this message.</returns>
    /// <remarks>
    ///     Linkage already proves the loader applies to the message: a loader registered for a base type or a
    ///     marker interface the message implements is linked as an indirect pre-stage handler and runs for every
    ///     matching message, so it counts the same as a direct one. Only the context has to match.
    /// </remarks>
    private static IEnumerable<IPreStageHandlerDescriptor> MatchingLoaders(IMessageDescriptor descriptor, Type requested)
    {
        return descriptor.PreStageHandlers
            .Concat(descriptor.IndirectPreStageHandlers)
            .Where(entry => entry.ContractType.IsGenericType
                            && entry.ContractType.GetGenericTypeDefinition() == LoaderContractDefinition
                            && NormalizeContextType(entry.ContractType.GetGenericArguments()[1]) == requested);
    }

    /// <summary>
    ///     Builds the composition error line for one requested context with zero or several matching loaders.
    /// </summary>
    /// <param name="descriptor">The message descriptor whose handler requests the context.</param>
    /// <param name="requested">The normalized requested context type.</param>
    /// <param name="matches">The loader descriptors producing that context for this message.</param>
    /// <returns>The offender line naming the message, the context, and the loaders that matched.</returns>
    private static string BuildOffender(
        IMessageDescriptor descriptor,
        Type requested,
        List<IPreStageHandlerDescriptor> matches)
    {
        var handlers = AllHandlers(descriptor)
            .Where(entry => RequestsContext(entry.HandlerType, requested))
            .Select(static entry => entry.HandlerType.Name)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static name => name, StringComparer.Ordinal)
            .ToList();

        var detail = matches.Count == 0
            ? "but no loader producing it is registered for the message. Register one "
              + $"'IMessageContextLoader<{descriptor.MessageType.Name}, {requested.Name}>' for the message."
            : "but several loaders producing it are registered for the message: "
              + string.Join(
                  ", ",
                  matches.Select(static entry => $"'{entry.HandlerType.Name}'").OrderBy(static name => name, StringComparer.Ordinal))
              + ". Keep exactly one.";

        return $"  {string.Join(", ", handlers)} handling '{descriptor.MessageType.Name}' requests "
               + $"'IMessageContext<{requested.Name}>' {detail}";
    }

    /// <summary>
    ///     Determines whether a handler type requests a loaded context through any public constructor.
    /// </summary>
    /// <param name="handlerType">The handler type to inspect.</param>
    /// <param name="requested">The normalized requested context type.</param>
    /// <returns><see langword="true" /> when a constructor takes the message context contract.</returns>
    private static bool RequestsContext(Type handlerType, Type requested)
    {
        return handlerType.GetConstructors()
            .SelectMany(static constructor => constructor.GetParameters())
            .Any(parameter => IsMessageContextRequest(parameter.ParameterType, out var context)
                              && NormalizeContextType(context) == requested);
    }
}
