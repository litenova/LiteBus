using System;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Gathers message types and open generic main handlers from symbol actions for one message kind.
/// </summary>
/// <remarks>
///     One instance serves one compilation and one <see cref="MessageKind" />. Symbol actions feed source types
///     through <see cref="Add" />. <see cref="ToMessageTypes" /> returns the analyzed assembly's own messages in
///     discovery order, while <see cref="ToOpenGenericMainHandlers" /> additionally appends referenced assemblies
///     from the shared <see cref="ReferencedAssemblyIndex" />, whose handlers still satisfy coverage.
/// </remarks>
internal sealed class MessageTypeCollector
{
    private readonly string[] _markerMetadataNames;

    private readonly string[] _handlerMetadataNames;

    private readonly ConcurrentDictionary<INamedTypeSymbol, byte> _processedMessages = new(SymbolEqualityComparer.Default);

    private readonly ConcurrentDictionary<INamedTypeSymbol, byte> _processedHandlers = new(SymbolEqualityComparer.Default);

    private readonly ConcurrentBag<MessageTypeRegistration> _sourceMessages = new();

    private readonly ConcurrentBag<INamedTypeSymbol> _sourceOpenGenericHandlers = new();

    private readonly LiteBusTypeCache _typeCache;

    private readonly MessageKind _kind;

    internal MessageTypeCollector(LiteBusTypeCache typeCache, MessageKind kind)
    {
        _typeCache = typeCache;
        _kind = kind;
        _markerMetadataNames = MessageAnalysis.GetMarkerMetadataNames(kind);
        _handlerMetadataNames = MessageAnalysis.GetOpenGenericHandlerMetadataNames(kind);
    }

    /// <summary>
    ///     Adds the message type and open generic main handler facts declared on one source type symbol.
    /// </summary>
    /// <param name="symbol">The candidate type symbol.</param>
    /// <remarks>
    ///     Symbol actions already deliver nested types, so this method never recurses.
    /// </remarks>
    internal void Add(INamedTypeSymbol symbol)
    {
        if (symbol.AllInterfaces.IsEmpty)
        {
            return;
        }

        TryAddMessage(symbol);
        TryAddOpenGenericHandler(symbol);
    }

    /// <summary>
    ///     Gets the message types declared in the analyzed assembly, in discovery order.
    /// </summary>
    /// <returns>The message type registrations declared in the analyzed assembly.</returns>
    /// <remarks>
    ///     Only types declared in the analyzed assembly are candidates. A message from a referenced assembly cannot be
    ///     annotated from here, so reporting it would produce a diagnostic with no available fix.
    /// </remarks>
    internal ImmutableArray<MessageTypeRegistration> ToMessageTypes()
    {
        var order = _typeCache.CompilationCache.GetSyntaxTreeOrder();
        var builder = ImmutableArray.CreateBuilder<MessageTypeRegistration>();

        builder.AddRange(_sourceMessages
            .Select(registration => (Registration: registration, Key: CompilationEndOrdering.GetOrderKey(registration.Location, order)))
            .OrderBy(entry => entry.Key?.TreeIndex ?? int.MaxValue)
            .ThenBy(entry => entry.Key?.SpanStart ?? int.MaxValue)
            .ThenBy(entry => LiteBusSymbols.GetMetadataName(entry.Registration.MessageType), StringComparer.Ordinal)
            .Select(entry => entry.Registration));

        return builder.ToImmutable();
    }

    internal ImmutableArray<INamedTypeSymbol> ToOpenGenericMainHandlers(CancellationToken cancellationToken = default)
    {
        var order = _typeCache.CompilationCache.GetSyntaxTreeOrder();
        var referenced = _typeCache.CompilationCache
            .GetReferencedAssemblyIndex(cancellationToken)
            .OpenGenericHandlersFor(_kind);

        var builder = ImmutableArray.CreateBuilder<INamedTypeSymbol>(_sourceOpenGenericHandlers.Count + referenced.Length);

        builder.AddRange(_sourceOpenGenericHandlers
            .Select(symbol => (Symbol: symbol, Key: CompilationEndOrdering.GetOrderKey(GetSymbolLocation(symbol), order)))
            .OrderBy(entry => entry.Key?.TreeIndex ?? int.MaxValue)
            .ThenBy(entry => entry.Key?.SpanStart ?? int.MaxValue)
            .ThenBy(entry => LiteBusSymbols.GetMetadataName(entry.Symbol), StringComparer.Ordinal)
            .Select(entry => entry.Symbol));

        builder.AddRange(referenced);

        return builder.ToImmutable();
    }

    private void TryAddMessage(INamedTypeSymbol symbol)
    {
        if (!MessageAnalysis.IsAnalyzableMessageType(symbol) ||
            !_processedMessages.TryAdd(symbol, 0))
        {
            return;
        }

        if (!MessageAnalysis.ImplementsAnyMarkerInterface(symbol, _typeCache, _markerMetadataNames))
        {
            return;
        }

        var compilation = _typeCache.Compilation;
        symbol = LiteBusSymbols.RetargetToCompilation(compilation, symbol);

        if (_kind == MessageKind.Query && MessageAnalysis.IsStreamQueryType(symbol, _typeCache))
        {
            return;
        }

        var location = LiteBusSymbols.GetDiagnosticLocation(
            compilation,
            symbol.Locations.FirstOrDefault(locationCandidate => locationCandidate.IsInSource) ??
            symbol.Locations.FirstOrDefault() ??
            Location.None);
        _sourceMessages.Add(new MessageTypeRegistration(symbol, location));
    }

    private void TryAddOpenGenericHandler(INamedTypeSymbol symbol)
    {
        if (!HandlerAnalysis.IsGenericTypeDefinition(symbol) ||
            !_processedHandlers.TryAdd(symbol, 0))
        {
            return;
        }

        if (HandlerAnalysis.UsesBareMessageTypeParameter(symbol) &&
            MessageAnalysis.ImplementsAnyMainHandlerInterface(symbol, _typeCache, _handlerMetadataNames))
        {
            _sourceOpenGenericHandlers.Add(LiteBusSymbols.RetargetToCompilation(_typeCache.Compilation, symbol));
        }
    }

    private static Location GetSymbolLocation(INamedTypeSymbol symbol)
    {
        return symbol.Locations.FirstOrDefault(locationCandidate => locationCandidate.IsInSource) ??
            symbol.Locations.FirstOrDefault() ??
            Location.None;
    }
}
