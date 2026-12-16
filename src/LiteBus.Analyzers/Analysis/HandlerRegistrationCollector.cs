using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Gathers handler registrations from symbol actions and reports them in discovery order at compilation end.
/// </summary>
/// <remarks>
///     One instance serves one compilation. Symbol actions feed source types through <see cref="Add" /> while
///     <see cref="ToSourceRegistrations" /> and <see cref="ToRegistrations" /> run at compilation end, where they
///     sort the gathered source facts, with <see cref="ToRegistrations" /> additionally appending registrations
///     from the shared <see cref="ReferencedAssemblyIndex" />.
/// </remarks>
internal sealed class HandlerRegistrationCollector
{
    /// <summary>
    ///     The handler types already added from source symbols.
    /// </summary>
    private readonly ConcurrentDictionary<INamedTypeSymbol, byte> _processed = new(SymbolEqualityComparer.Default);

    /// <summary>
    ///     The registration groups gathered from source types, one group per matching type in interface order.
    /// </summary>
    private readonly ConcurrentBag<List<HandlerRegistration>> _sourceGroups = new();

    /// <summary>
    ///     The per-compilation type cache.
    /// </summary>
    private readonly LiteBusTypeCache _typeCache;

    /// <summary>
    ///     Initializes a new instance of the <see cref="HandlerRegistrationCollector" /> class.
    /// </summary>
    /// <param name="typeCache">The per-compilation type cache.</param>
    internal HandlerRegistrationCollector(LiteBusTypeCache typeCache)
    {
        _typeCache = typeCache;
    }

    /// <summary>
    ///     Adds the handler registrations declared on one source type symbol.
    /// </summary>
    /// <param name="symbol">The candidate handler type symbol.</param>
    /// <remarks>
    ///     Symbol actions already deliver nested types, so this method never recurses. Matches keep
    ///     <see cref="INamedTypeSymbol.AllInterfaces" /> order inside the group and defer list and location
    ///     allocation until a handler interface actually matches.
    /// </remarks>
    internal void Add(INamedTypeSymbol symbol)
    {
        if (symbol.TypeKind == TypeKind.Interface || !_processed.TryAdd(symbol, 0))
        {
            return;
        }

        var group = CreateRegistrations(symbol);

        if (group is not null)
        {
            _sourceGroups.Add(group);
        }
    }

    /// <summary>
    ///     Gets the handler registrations declared in the analyzed assembly, in discovery order.
    /// </summary>
    /// <returns>The handler registrations declared in the analyzed assembly.</returns>
    /// <remarks>
    ///     Rules that report a location the author can fix use these candidates, while rules that only need handlers
    ///     as satisfiers use <see cref="ToRegistrations" />, which additionally appends referenced assemblies.
    /// </remarks>
    internal ImmutableArray<HandlerRegistration> ToSourceRegistrations()
    {
        var order = _typeCache.CompilationCache.GetSyntaxTreeOrder();

        return [.. _sourceGroups
            .SelectMany(group => group)
            .Select(registration => (Registration: registration, Key: CompilationEndOrdering.GetOrderKey(registration.Location, order)))
            .OrderBy(entry => entry.Key?.TreeIndex ?? int.MaxValue)
            .ThenBy(entry => entry.Key?.SpanStart ?? int.MaxValue)
            .ThenBy(entry => LiteBusSymbols.GetMetadataName(entry.Registration.HandlerType), StringComparer.Ordinal)
            .Select(entry => entry.Registration)];
    }

    /// <summary>
    ///     Gets all handler registrations: gathered source facts in discovery order, then referenced assemblies from
    ///     the shared compilation-end index.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>All discovered handler registrations.</returns>
    internal ImmutableArray<HandlerRegistration> ToRegistrations(CancellationToken cancellationToken = default)
    {
        var sourceRegistrations = ToSourceRegistrations();
        var referencedHandlers = _typeCache.CompilationCache
            .GetReferencedAssemblyIndex(cancellationToken)
            .Handlers;

        if (referencedHandlers.IsEmpty)
        {
            return sourceRegistrations;
        }

        var builder = ImmutableArray.CreateBuilder<HandlerRegistration>(sourceRegistrations.Length + referencedHandlers.Length);
        builder.AddRange(sourceRegistrations);

        foreach (var registration in referencedHandlers)
        {
            if (!_processed.ContainsKey(registration.HandlerType))
            {
                builder.Add(registration);
            }
        }

        return builder.ToImmutable();
    }

    /// <summary>
    ///     Creates the handler registrations declared on one type symbol in interface order.
    /// </summary>
    /// <param name="symbol">The candidate handler type symbol.</param>
    /// <returns>
    ///     The registrations declared on the symbol, or <see langword="null" /> when it implements no handler
    ///     interface.
    /// </returns>
    private List<HandlerRegistration>? CreateRegistrations(INamedTypeSymbol symbol)
    {
        var interfaces = symbol.AllInterfaces;

        if (interfaces.IsEmpty)
        {
            return null;
        }

        List<HandlerRegistration>? group = null;
        Location? location = null;

        foreach (var handlerInterface in interfaces)
        {
            var pipeline = HandlerAnalysis.GetPipeline(_typeCache, handlerInterface);

            if (pipeline is null)
            {
                continue;
            }

            if (group is null)
            {
                location = LiteBusSymbols.GetDiagnosticLocation(
                    _typeCache.Compilation,
                    symbol.Locations.FirstOrDefault(locationCandidate => locationCandidate.IsInSource) ??
                    symbol.Locations.FirstOrDefault() ??
                    Location.None);
                group = new List<HandlerRegistration>(1);
            }

            var messageType = handlerInterface.TypeArguments[0];
            group.Add(new HandlerRegistration(symbol, messageType, pipeline, location!));
        }

        return group;
    }
}
