using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Shared command handler discovery for the command handler discipline rules.
/// </summary>
/// <remarks>
///     <para>
///         Both LB1023 and LB1024 apply to command handlers: types implementing
///         <c>ICommandHandler&lt;TCommand&gt;</c> or <c>ICommandHandler&lt;TCommand, TCommandResult&gt;</c>, and
///         messaging-level main handlers (<c>IAsyncMessageHandler&lt;TMessage&gt;</c>,
///         <c>IAsyncMessageHandler&lt;TMessage, TMessageResult&gt;</c>, or
///         <c>IMessageHandler&lt;TMessage, TMessageResult&gt;</c>) whose message type is a command.
///     </para>
///     <para>
///         Stream handlers are not covered: streaming answers a sequence of results, which is a query shape, so a
///         stream handler constrained to commands has no pipeline that would call it.
///     </para>
///     <para>
///         Every well-known symbol comes from the per-compilation <see cref="LiteBusKnownSymbols" /> table, and the
///         messaging-level main handler interfaces are resolved once by the calling analyzer at compilation start and
///         passed in. No member of this type resolves a type by metadata name, so repeated checks stay dictionary and
///         interface-list lookups only.
///     </para>
/// </remarks>
internal static class CommandHandlerAnalysis
{
    /// <summary>
    ///     Determines whether the type is a command handler.
    /// </summary>
    /// <param name="type">The candidate handler type symbol.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <param name="messagingHandlerInterfaces">
    ///     The resolved messaging-level main handler interfaces, resolved once per compilation by the caller.
    /// </param>
    /// <returns><see langword="true" /> when the type handles commands; otherwise, <see langword="false" />.</returns>
    internal static bool IsCommandHandler(
        INamedTypeSymbol type,
        LiteBusKnownSymbols symbols,
        ImmutableArray<INamedTypeSymbol> messagingHandlerInterfaces)
    {
        foreach (var candidate in type.AllInterfaces)
        {
            var original = candidate.OriginalDefinition;

            if (symbols.ICommandHandler is not null &&
                SymbolEqualityComparer.Default.Equals(original, symbols.ICommandHandler))
            {
                return true;
            }

            if (symbols.ICommandHandlerWithResult is not null &&
                SymbolEqualityComparer.Default.Equals(original, symbols.ICommandHandlerWithResult))
            {
                return true;
            }
        }

        return ImplementsMessagingHandlerForCommands(type, symbols, messagingHandlerInterfaces);
    }

    /// <summary>
    ///     Determines whether the message type is a command.
    /// </summary>
    /// <param name="messageType">The candidate message type symbol.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <returns><see langword="true" /> when the message type is a command; otherwise, <see langword="false" />.</returns>
    internal static bool IsCommandMessage(ITypeSymbol messageType, LiteBusKnownSymbols symbols)
    {
        if (symbols.ICommand is null && symbols.ICommandWithResult is null)
        {
            return false;
        }

        return MatchesAnyMarker(messageType, symbols.ICommand, symbols.ICommandWithResult, null, null);
    }

    /// <summary>
    ///     Determines whether the message type is a query or a stream query.
    /// </summary>
    /// <param name="messageType">The candidate message type symbol.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <returns><see langword="true" /> when the message type is a query; otherwise, <see langword="false" />.</returns>
    internal static bool IsQueryMessage(ITypeSymbol messageType, LiteBusKnownSymbols symbols)
    {
        if (symbols.IQuery is null && symbols.IQueryWithResult is null && symbols.IStreamQuery is null)
        {
            return false;
        }

        return MatchesAnyMarker(messageType, symbols.IQuery, symbols.IQueryWithResult, symbols.IStreamQuery, null);
    }

    /// <summary>
    ///     Determines whether the message type is declared read-only through <c>IReadOnlyMessage</c> or a query
    ///     contract.
    /// </summary>
    /// <param name="messageType">The candidate message type symbol.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <returns><see langword="true" /> when the message type is read-only; otherwise, <see langword="false" />.</returns>
    /// <remarks>
    ///     LB1003 and LB1023 share this check so custom read-only messages mediated through <c>IMessageMediator</c>
    ///     receive the same purity enforcement and nested-read allowance as <c>IQuery</c>.
    /// </remarks>
    internal static bool IsReadOnlyMessage(ITypeSymbol messageType, LiteBusKnownSymbols symbols)
    {
        if (symbols.IReadOnlyMessage is not null &&
            MatchesAnyMarker(messageType, symbols.IReadOnlyMessage, null, null, null))
        {
            return true;
        }

        return IsQueryMessage(messageType, symbols);
    }

    /// <summary>
    ///     Determines whether the message type is an event.
    /// </summary>
    /// <param name="messageType">The candidate message type symbol.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <returns><see langword="true" /> when the message type is an event; otherwise, <see langword="false" />.</returns>
    internal static bool IsEventMessage(ITypeSymbol messageType, LiteBusKnownSymbols symbols)
    {
        if (symbols.IEvent is null)
        {
            return false;
        }

        return MatchesAnyMarker(messageType, symbols.IEvent, null, null, null);
    }

    /// <summary>
    ///     Determines whether the type implements a messaging-level main handler for commands.
    /// </summary>
    /// <param name="type">The candidate handler type symbol.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <param name="messagingHandlerInterfaces">
    ///     The resolved messaging-level main handler interfaces, resolved once per compilation by the caller.
    /// </param>
    /// <returns><see langword="true" /> when a messaging handler message type is a command; otherwise, <see langword="false" />.</returns>
    private static bool ImplementsMessagingHandlerForCommands(
        INamedTypeSymbol type,
        LiteBusKnownSymbols symbols,
        ImmutableArray<INamedTypeSymbol> messagingHandlerInterfaces)
    {
        if (messagingHandlerInterfaces.IsEmpty)
        {
            return false;
        }

        foreach (var candidate in type.AllInterfaces)
        {
            foreach (var handler in messagingHandlerInterfaces)
            {
                if (SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, handler) &&
                    candidate.TypeArguments.Length > 0 &&
                    IsCommandMessage(candidate.TypeArguments[0], symbols))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether the message type matches one of the marker interfaces.
    /// </summary>
    /// <param name="messageType">The candidate message type symbol.</param>
    /// <param name="firstMarker">The first marker interface, when referenced.</param>
    /// <param name="secondMarker">The second marker interface, when referenced.</param>
    /// <param name="thirdMarker">The third marker interface, when referenced.</param>
    /// <param name="visited">The type parameters already inspected while following constraints, when following any.</param>
    /// <returns><see langword="true" /> when the message type matches a marker; otherwise, <see langword="false" />.</returns>
    private static bool MatchesAnyMarker(
        ITypeSymbol messageType,
        INamedTypeSymbol? firstMarker,
        INamedTypeSymbol? secondMarker,
        INamedTypeSymbol? thirdMarker,
        HashSet<ITypeParameterSymbol>? visited)
    {
        if (messageType is ITypeParameterSymbol typeParameter)
        {
            visited ??= new HashSet<ITypeParameterSymbol>(SymbolEqualityComparer.Default);

            if (!visited.Add(typeParameter))
            {
                return false;
            }

            foreach (var constraint in typeParameter.ConstraintTypes)
            {
                if (MatchesAnyMarker(constraint, firstMarker, secondMarker, thirdMarker, visited))
                {
                    return true;
                }
            }

            return false;
        }

        if (IsMarker(messageType, firstMarker) || IsMarker(messageType, secondMarker) || IsMarker(messageType, thirdMarker))
        {
            return true;
        }

        foreach (var candidate in messageType.AllInterfaces)
        {
            if (IsMarker(candidate, firstMarker) || IsMarker(candidate, secondMarker) || IsMarker(candidate, thirdMarker))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether a candidate type is the given marker interface.
    /// </summary>
    /// <param name="candidate">The candidate type symbol.</param>
    /// <param name="marker">The marker interface symbol, when referenced.</param>
    /// <returns><see langword="true" /> when the candidate is the marker; otherwise, <see langword="false" />.</returns>
    private static bool IsMarker(ITypeSymbol candidate, INamedTypeSymbol? marker)
    {
        return marker is not null &&
               SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, marker);
    }
}
