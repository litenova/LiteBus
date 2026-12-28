using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Orders registrations gathered from concurrent symbol actions into source discovery order.
/// </summary>
/// <remarks>
///     Symbol actions run concurrently and in no defined order, while duplicate and missing-handler
///     diagnostics name a first and a second handler. Sorting gathered facts by tree position and span
///     start reproduces the discovery order of a tree walk. The order map is built at compilation end
///     only, where reading the compilation file list binds nothing.
/// </remarks>
internal static class CompilationEndOrdering
{
    internal static Dictionary<SyntaxTree, int> GetSyntaxTreeOrder(Compilation compilation)
    {
        return LiteBusCompilationCache.Get(compilation).GetSyntaxTreeOrder();
    }

    internal static (int TreeIndex, int SpanStart)? GetOrderKey(Location location, Dictionary<SyntaxTree, int> order)
    {
        if (location.SourceTree is SyntaxTree tree && order.TryGetValue(tree, out var index))
        {
            return (index, location.SourceSpan.Start);
        }

        return null;
    }
}
