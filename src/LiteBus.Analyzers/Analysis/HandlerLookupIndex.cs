using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Indexes concrete main handlers by message type so coverage queries run in <c>O(1)</c> for exact matches and
///     <c>O(depth + interfaces)</c> for base-type and interface handlers instead of scanning every handler.
/// </summary>
internal sealed class HandlerLookupIndex
{
    private readonly Dictionary<ITypeSymbol, HandlerRegistration> _byMessageType;

    private readonly List<HandlerRegistration> _polymorphicHandlers;

    internal HandlerLookupIndex(ImmutableArray<HandlerRegistration> handlers)
    {
        _byMessageType = new Dictionary<ITypeSymbol, HandlerRegistration>(SymbolEqualityComparer.Default);
        _polymorphicHandlers = [];

        foreach (var handler in handlers)
        {
            var messageType = handler.MessageType;

            if (messageType.TypeKind == TypeKind.TypeParameter ||
                HandlerAnalysis.IsGenericTypeDefinition(messageType))
            {
                continue;
            }

            if (!_byMessageType.ContainsKey(messageType))
            {
                _byMessageType[messageType] = handler;
            }

            if (messageType.TypeKind == TypeKind.Interface ||
                (messageType.TypeKind == TypeKind.Class && !messageType.IsSealed))
            {
                _polymorphicHandlers.Add(handler);
            }
        }
    }

    internal bool Covers(INamedTypeSymbol messageType, Compilation compilation)
    {
        return TryFindCoveringHandler(messageType, compilation, out _);
    }

    internal bool TryFindCoveringHandler(
        INamedTypeSymbol messageType,
        Compilation compilation,
        out HandlerRegistration? handler)
    {
        if (messageType is null)
        {
            throw new ArgumentNullException(nameof(messageType));
        }

        if (_byMessageType.Count == 0)
        {
            handler = null;
            return false;
        }

        if (_byMessageType.TryGetValue(messageType, out var exact))
        {
            handler = exact;
            return true;
        }

        if (_polymorphicHandlers.Count == 0)
        {
            handler = null;
            return false;
        }

        for (var baseType = messageType.BaseType; baseType is not null; baseType = baseType.BaseType)
        {
            if (_byMessageType.TryGetValue(baseType, out var baseHandler))
            {
                handler = baseHandler;
                return true;
            }
        }

        foreach (var implemented in messageType.AllInterfaces)
        {
            if (_byMessageType.TryGetValue(implemented, out var interfaceHandler))
            {
                handler = interfaceHandler;
                return true;
            }
        }

        // Preserve exact Roslyn assignability semantics for contravariant generic interfaces or custom conversions.
        foreach (var candidate in _polymorphicHandlers)
        {
            if (compilation.ClassifyCommonConversion(messageType, candidate.MessageType).IsImplicit)
            {
                handler = candidate;
                return true;
            }
        }

        handler = null;
        return false;
    }
}
