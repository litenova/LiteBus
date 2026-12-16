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
    /// <summary>
    ///     Indexes recorded <c>Describe</c> method bodies by <see cref="IMethodSymbol.OriginalDefinition" /> so
    ///     compilation-end lookup runs in <c>O(1)</c> without hydrating syntax references.
    /// </summary>
    private readonly ConcurrentDictionary<IMethodSymbol, ConcurrentBag<(
        IMethodSymbol Method,
        ImmutableArray<ITypeSymbol> DeclaredValues,
        bool StatesAuditPosition,
        bool PassesCollector,
        SyntaxTree Tree,
        TextSpan Span)>> _describeBodiesByOriginal = new(SymbolEqualityComparer.Default);

    /// <summary>
    ///     Gets the command message candidates declared in the analyzed assembly.
    /// </summary>
    internal ConcurrentBag<MessageTypeRegistration> Commands { get; } = new();

    /// <summary>
    ///     Gets the query message candidates declared in the analyzed assembly.
    /// </summary>
    internal ConcurrentBag<MessageTypeRegistration> Queries { get; } = new();

    /// <summary>
    ///     Gets the stream query message candidates declared in the analyzed assembly.
    /// </summary>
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

    /// <summary>
    ///     Gets the open generic main handlers declared in the analyzed assembly, each paired with the message kind
    ///     it handles.
    /// </summary>
    internal ConcurrentBag<(INamedTypeSymbol HandlerType, MessageKind Kind)> OpenGenericHandlers { get; } = new();

    /// <summary>
    ///     Gets the keyed definitions, each pairing the described message type with the declared value type.
    /// </summary>
    internal ConcurrentBag<(INamedTypeSymbol Described, ITypeSymbol Value)> KeyedDefinitions { get; } = new();

    /// <summary>
    ///     Gets the describing definitions, each pairing the definition type with the described message type.
    /// </summary>
    internal ConcurrentBag<(INamedTypeSymbol Definition, INamedTypeSymbol Described)> DescribingDefinitions { get; } =
        new();

    /// <summary>
    ///     Gets the catalog <c>Describe</c> and <c>Replace</c> calls, each pairing the described message with what
    ///     the lambda declares.
    /// </summary>
    internal ConcurrentBag<(
        INamedTypeSymbol Described,
        ImmutableArray<ITypeSymbol> DeclaredValues,
        bool StatesAuditPosition,
        bool PassesCollector)> CatalogFacts
    { get; } = new();

    /// <summary>
    ///     Gets the source attribute classes annotated as declaring a value type.
    /// </summary>
    internal ConcurrentBag<(INamedTypeSymbol AttributeClass, INamedTypeSymbol DeclaredValue)>
        SourceDeclaringAttributes
    { get; } = new();

    /// <summary>
    ///     Gets the required declaration names configured per syntax tree.
    /// </summary>
    internal ConcurrentBag<(SyntaxTree Tree, string[] Names)> TreeOptions { get; } = new();

    /// <summary>
    ///     Gets the message candidates for one message kind.
    /// </summary>
    /// <param name="kind">The message kind.</param>
    /// <returns>The candidates collected for that kind.</returns>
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

    /// <summary>
    ///     Records a parsed <c>Describe</c> method body indexed by <see cref="IMethodSymbol.OriginalDefinition" />.
    /// </summary>
    /// <param name="method">The declared <c>Describe</c> method symbol.</param>
    /// <param name="declaredValues">The declared or exempted value types.</param>
    /// <param name="statesAuditPosition">Whether the body calls <c>Audited</c> or <c>NotAudited</c>.</param>
    /// <param name="passesCollector">Whether the body delegates the collector to another method.</param>
    /// <param name="tree">The syntax tree declaring the body.</param>
    /// <param name="span">The syntax span of the method declaration.</param>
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

    /// <summary>
    ///     Attempts to retrieve the recorded bodies for a <c>Describe</c> method symbol in <c>O(1)</c>.
    /// </summary>
    /// <param name="method">The resolved <c>Describe</c> method symbol.</param>
    /// <param name="bodies">When this method returns <see langword="true" />, the recorded bodies for the method.</param>
    /// <returns><see langword="true" /> when at least one recorded body exists; otherwise, <see langword="false" />.</returns>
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
