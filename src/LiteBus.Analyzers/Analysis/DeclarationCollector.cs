using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Collects declaration facts gathered by symbol, syntax node, and syntax tree actions for one compilation.
/// </summary>
/// <remarks>
///     Actions run concurrently and in no defined order, so every fact bag is a concurrent collection. The
///     compilation-end action sorts and evaluates the facts.
/// </remarks>
internal sealed class DeclarationCollector
{
    private readonly ConcurrentDictionary<IMethodSymbol, ConcurrentBag<(
        IMethodSymbol Method,
        ImmutableArray<ITypeSymbol> DeclaredValues,
        bool StatesAuditPosition,
        bool PassesCollector,
        SyntaxTree Tree,
        TextSpan Span)>> _describeBodiesByOriginal = new(SymbolEqualityComparer.Default);

    internal ConcurrentBag<MessageTypeRegistration> Commands { get; } = new();

    internal ConcurrentBag<MessageTypeRegistration> Queries { get; } = new();

    internal ConcurrentBag<MessageTypeRegistration> StreamQueries { get; } = new();

    /// <summary>
    ///     Gets the concrete main handler registrations declared in the analyzed assembly.
    /// </summary>
    /// <remarks>
    ///     Only main handlers settle whether a message is judged here: a command handler for commands, a query
    ///     handler for queries, and a stream query handler for stream queries. Pipeline stages such as pre-handlers,
    ///     validators, and completion handlers do not make the message handled.
    /// </remarks>
    internal ConcurrentBag<HandlerRegistration> MainHandlers { get; } = new();

    internal ConcurrentBag<(INamedTypeSymbol HandlerType, MessageKind Kind)> OpenGenericHandlers { get; } = new();

    internal ConcurrentBag<(INamedTypeSymbol Described, ITypeSymbol Value)> KeyedDefinitions { get; } = new();

    internal ConcurrentBag<(INamedTypeSymbol Definition, INamedTypeSymbol Described)> DescribingDefinitions { get; } =
        new();

    internal ConcurrentBag<(
        INamedTypeSymbol Described,
        ImmutableArray<ITypeSymbol> DeclaredValues,
        bool StatesAuditPosition,
        bool PassesCollector)> CatalogFacts
    { get; } = new();

    internal ConcurrentBag<(INamedTypeSymbol AttributeClass, INamedTypeSymbol DeclaredValue)>
        SourceDeclaringAttributes
    { get; } = new();

    internal ConcurrentBag<(SyntaxTree Tree, string[] Names)> TreeOptions { get; } = new();

    internal ConcurrentBag<MessageTypeRegistration> Messages(MessageKind kind)
    {
        return kind switch
        {
            MessageKind.Command => Commands,
            MessageKind.Query => Queries,
            MessageKind.StreamQuery => StreamQueries,
            _ => Queries
        };
    }

    internal void AddDescribeBody(
        IMethodSymbol method,
        ImmutableArray<ITypeSymbol> declaredValues,
        bool statesAuditPosition,
        bool passesCollector,
        SyntaxTree tree,
        TextSpan span)
    {
        var bag = _describeBodiesByOriginal.GetOrAdd(
            method.OriginalDefinition,
            static _ => new ConcurrentBag<(
                IMethodSymbol Method,
                ImmutableArray<ITypeSymbol> DeclaredValues,
                bool StatesAuditPosition,
                bool PassesCollector,
                SyntaxTree Tree,
                TextSpan Span)>());

        bag.Add((method, declaredValues, statesAuditPosition, passesCollector, tree, span));
    }

    internal bool TryGetDescribeBodies(
        IMethodSymbol method,
        out ConcurrentBag<(
            IMethodSymbol Method,
            ImmutableArray<ITypeSymbol> DeclaredValues,
            bool StatesAuditPosition,
            bool PassesCollector,
            SyntaxTree Tree,
            TextSpan Span)> bodies)
    {
        return _describeBodiesByOriginal.TryGetValue(method.OriginalDefinition, out bodies);
    }
}
