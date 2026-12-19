using System;
using System.Collections.Generic;
using System.Linq;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Messaging.Parsing;

/// <summary>
///     Fails composition when a registered handler requests a parsed message with no unambiguous parser.
/// </summary>
/// <remarks>
///     <para>
///         A handler takes its parsed payload through <see cref="IParsedMessage{TParsed}" /> while keeping its exact
///         <c>ICommandHandler</c> or <c>IQueryHandler</c> signature, so the registry never sees the dependency: the
///         constructor parameter is the only record of it. The startup check reads those parameters back and requires
///         exactly one <see cref="IMessageParser{TMessage, TParsed}" /> registered for the handler's message type per
///         requested payload. Zero means the handler would fail on first read; two means two parsers would publish
///         and the last one to run would win.
///     </para>
///     <para>
///         It runs after every module has been built, because the commands and queries a parser covers are registered
///         by modules that build after the messaging module. Every offender is named, because a team adopting parsing
///         meets several at once and fixing them one restart at a time would make the feature unusable.
///     </para>
///     <para>
///         Parsed types compare exactly when closed: a handler requesting <c>Parsed&lt;string&gt;</c> matches only
///         a parser producing <c>Parsed&lt;string&gt;</c>, never one producing <c>Parsed&lt;int&gt;</c>. An open
///         generic request such as <c>IParsedMessage&lt;Parsed&lt;T&gt;&gt;</c> compares by generic type
///         definition, so it matches an open generic parser producing the same shape; the two close over the
///         same runtime message, which is what makes them the same slot.
///     </para>
/// </remarks>
internal static class ParsedMessageCompositionValidator
{
    /// <summary>
    ///     The open generic contract a parser registers under, read from each pre-stage descriptor.
    /// </summary>
    private static readonly Type ParserContractDefinition = typeof(IMessageParser<,>);

    /// <summary>
    ///     The open generic contract a handler requests, read from each handler constructor.
    /// </summary>
    private static readonly Type ParsedMessageContractDefinition = typeof(IParsedMessage<>);

    /// <summary>
    ///     Verifies that every parsed payload a registered handler requests has exactly one matching parser.
    /// </summary>
    /// <param name="reader">The registry holding every registered message descriptor.</param>
    /// <exception cref="ArgumentNullException"><paramref name="reader" /> is <see langword="null" />.</exception>
    /// <exception cref="PipelineContractException">
    ///     One or more handlers request a parsed payload with zero or several matching parsers. The message names
    ///     every offender with its message type and the parsers that matched.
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

            foreach (var requested in RequestedParsedTypes(descriptor).OrderBy(static type => type.FullName, StringComparer.Ordinal))
            {
                var matches = MatchingParsers(descriptor, requested).ToList();

                if (matches.Count != 1)
                {
                    offenders.Add(BuildOffender(descriptor, requested, matches));
                }
            }
        }

        if (offenders.Count > 0)
        {
            throw new PipelineContractException(
                "One or more registered handlers request a parsed message with no unambiguous parser. Every "
                + "'IParsedMessage<TParsed>' a handler injects needs exactly one 'IMessageParser<TMessage, TParsed>' "
                + "registered for that handler's message type:"
                + Environment.NewLine
                + string.Join(Environment.NewLine, offenders));
        }
    }

    /// <summary>
    ///     Collects every parsed payload type the handlers of one message request through their constructors.
    /// </summary>
    /// <param name="descriptor">The message descriptor whose handlers are inspected.</param>
    /// <returns>The distinct requested payload types.</returns>
    /// <remarks>
    ///     Every role is inspected, not only the main handler: a post-handler or completion handler observing the
    ///     parsed value needs the same parser the main handler does. The parser runs in the validator stage either
    ///     way, so no role imposes an ordering the stage cannot honor; error handlers are included for the same
    ///     existence reason even though a fault may precede the parse.
    /// </remarks>
    private static HashSet<Type> RequestedParsedTypes(IMessageDescriptor descriptor)
    {
        var requested = new HashSet<Type>();

        foreach (var handler in AllHandlers(descriptor))
        {
            foreach (var constructor in handler.HandlerType.GetConstructors())
            {
                foreach (var parameter in constructor.GetParameters())
                {
                    if (IsParsedMessageRequest(parameter.ParameterType, out var parsed))
                    {
                        requested.Add(NormalizeParsedType(parsed));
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
    ///     Determines whether a constructor parameter requests a parsed payload.
    /// </summary>
    /// <param name="parameterType">The constructor parameter type to test.</param>
    /// <param name="parsed">When this method returns <see langword="true" />, the requested payload type.</param>
    /// <returns><see langword="true" /> when the parameter is an <see cref="IParsedMessage{TParsed}" />.</returns>
    private static bool IsParsedMessageRequest(Type parameterType, out Type parsed)
    {
        if (parameterType.IsGenericType
            && parameterType.GetGenericTypeDefinition() == ParsedMessageContractDefinition)
        {
            parsed = parameterType.GetGenericArguments()[0];
            return true;
        }

        parsed = null!;
        return false;
    }

    /// <summary>
    ///     Normalizes a parsed type so the same open generic shape compares equal with different type arguments.
    /// </summary>
    /// <param name="parsed">The parsed type to normalize.</param>
    /// <returns>
    ///     The generic type definition for a type carrying generic parameters, otherwise the type itself.
    /// </returns>
    /// <remarks>
    ///     Closed generic types keep their type arguments, so <c>Parsed&lt;string&gt;</c> and <c>Parsed&lt;int&gt;</c>
    ///     stay different slots; only a type that still carries generic parameters compares by definition.
    /// </remarks>
    private static Type NormalizeParsedType(Type parsed)
    {
        return parsed.ContainsGenericParameters && parsed.IsGenericType
            ? parsed.GetGenericTypeDefinition()
            : parsed;
    }

    /// <summary>
    ///     Finds the parsers linked to a message that produce a requested payload type.
    /// </summary>
    /// <param name="descriptor">The message descriptor carrying the linked parser descriptors.</param>
    /// <param name="requested">The normalized requested payload type.</param>
    /// <returns>The parser descriptors producing that payload for this message.</returns>
    /// <remarks>
    ///     Linkage already proves the parser applies to the message: a parser registered for a base type is linked
    ///     as an indirect pre-stage handler and runs for every derived message, so it counts the same as a direct
    ///     one. Only the payload has to match.
    /// </remarks>
    private static IEnumerable<IPreStageHandlerDescriptor> MatchingParsers(IMessageDescriptor descriptor, Type requested)
    {
        return descriptor.PreStageHandlers
            .Concat(descriptor.IndirectPreStageHandlers)
            .Where(entry => entry.ContractType.IsGenericType
                            && entry.ContractType.GetGenericTypeDefinition() == ParserContractDefinition
                            && NormalizeParsedType(entry.ContractType.GetGenericArguments()[1]) == requested);
    }

    /// <summary>
    ///     Builds the composition error line for one requested payload with zero or several matching parsers.
    /// </summary>
    /// <param name="descriptor">The message descriptor whose handler requests the payload.</param>
    /// <param name="requested">The normalized requested payload type.</param>
    /// <param name="matches">The parser descriptors producing that payload for this message.</param>
    /// <returns>The offender line naming the message, the payload, and the parsers that matched.</returns>
    private static string BuildOffender(
        IMessageDescriptor descriptor,
        Type requested,
        List<IPreStageHandlerDescriptor> matches)
    {
        var handlers = AllHandlers(descriptor)
            .Where(entry => RequestsParsed(entry.HandlerType, requested))
            .Select(static entry => entry.HandlerType.Name)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static name => name, StringComparer.Ordinal)
            .ToList();

        var detail = matches.Count == 0
            ? "but no parser producing it is registered for the message. Register one "
              + $"'IMessageParser<{descriptor.MessageType.Name}, {requested.Name}>' for the message."
            : "but several parsers producing it are registered for the message: "
              + string.Join(
                  ", ",
                  matches.Select(static entry => $"'{entry.HandlerType.Name}'").OrderBy(static name => name, StringComparer.Ordinal))
              + ". Keep exactly one.";

        return $"  {string.Join(", ", handlers)} handling '{descriptor.MessageType.Name}' requests "
               + $"'IParsedMessage<{requested.Name}>' {detail}";
    }

    /// <summary>
    ///     Determines whether a handler type requests a parsed payload through any public constructor.
    /// </summary>
    /// <param name="handlerType">The handler type to inspect.</param>
    /// <param name="requested">The normalized requested payload type.</param>
    /// <returns><see langword="true" /> when a constructor takes the parsed message contract.</returns>
    private static bool RequestsParsed(Type handlerType, Type requested)
    {
        return handlerType.GetConstructors()
            .SelectMany(static constructor => constructor.GetParameters())
            .Any(parameter => IsParsedMessageRequest(parameter.ParameterType, out var parsed)
                              && NormalizeParsedType(parsed) == requested);
    }
}
