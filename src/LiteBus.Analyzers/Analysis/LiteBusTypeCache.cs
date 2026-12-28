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
    private readonly ConcurrentDictionary<string, byte> _seenAdHoc = new(StringComparer.Ordinal);

    private int _handlerMapUsed;

    internal LiteBusTypeCache(Compilation compilation)
    {
        CompilationCache = LiteBusCompilationCache.Get(compilation);
        Compilation = compilation;
    }

    internal Compilation Compilation { get; }

    internal LiteBusCompilationCache CompilationCache { get; }

    internal LiteBusKnownSymbols Symbols => CompilationCache.Symbols;

    internal int LookupCount =>
        (Volatile.Read(ref _handlerMapUsed) != 0 ? Symbols.HandlerInterfaceLookupCount : 0) + _seenAdHoc.Count;

    internal void MarkHandlerMapUsed()
    {
        if (Volatile.Read(ref _handlerMapUsed) == 0)
        {
            Volatile.Write(ref _handlerMapUsed, 1);
        }
    }

    internal INamedTypeSymbol? GetType(string metadataName)
    {
        _seenAdHoc.TryAdd(metadataName, 0);
        return CompilationCache.GetTypeByMetadataName(metadataName);
    }
}
