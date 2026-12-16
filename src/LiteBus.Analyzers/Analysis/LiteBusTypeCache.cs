using System;
using System.Collections.Concurrent;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Caches compilation type resolutions so handler and message collection passes resolve each metadata name once,
///     backed by the shared <see cref="LiteBusCompilationCache" /> with lock-free concurrent reads.
/// </summary>
internal sealed class LiteBusTypeCache
{
    /// <summary>
    ///     Tracks distinct ad-hoc metadata names looked up through <see cref="GetType" /> on this facade.
    /// </summary>
    private readonly ConcurrentDictionary<string, byte> _seenAdHoc = new(StringComparer.Ordinal);

    /// <summary>
    ///     Non-zero once the shared handler interface table has been queried through this facade.
    /// </summary>
    private int _handlerMapUsed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="LiteBusTypeCache" /> class.
    /// </summary>
    /// <param name="compilation">The compilation being analyzed.</param>
    internal LiteBusTypeCache(Compilation compilation)
    {
        CompilationCache = LiteBusCompilationCache.Get(compilation);
        Compilation = compilation;
    }

    /// <summary>
    ///     Gets the compilation being analyzed.
    /// </summary>
    internal Compilation Compilation { get; }

    /// <summary>
    ///     Gets the shared per-compilation cache backing this type cache.
    /// </summary>
    internal LiteBusCompilationCache CompilationCache { get; }

    /// <summary>
    ///     Gets the pre-resolved lock-free LiteBus symbol table for this compilation.
    /// </summary>
    internal LiteBusKnownSymbols Symbols => CompilationCache.Symbols;

    /// <summary>
    ///     Gets the number of distinct metadata names resolved through this cache.
    /// </summary>
    internal int LookupCount =>
        (Volatile.Read(ref _handlerMapUsed) != 0 ? Symbols.HandlerInterfaceLookupCount : 0) + _seenAdHoc.Count;

    /// <summary>
    ///     Records that the shared handler interface map was consulted through this facade.
    /// </summary>
    internal void MarkHandlerMapUsed()
    {
        if (Volatile.Read(ref _handlerMapUsed) == 0)
        {
            Volatile.Write(ref _handlerMapUsed, 1);
        }
    }

    /// <summary>
    ///     Resolves a type symbol from the compilation using its metadata name, caching the result lock-free.
    /// </summary>
    /// <param name="metadataName">The fully qualified metadata name.</param>
    /// <returns>The resolved type symbol, if present.</returns>
    internal INamedTypeSymbol? GetType(string metadataName)
    {
        _seenAdHoc.TryAdd(metadataName, 0);
        return CompilationCache.GetTypeByMetadataName(metadataName);
    }
}
