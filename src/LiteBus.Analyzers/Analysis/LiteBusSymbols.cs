using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Well-known LiteBus metadata names and helper methods used by analyzers.
/// </summary>
internal static class LiteBusSymbols
{
    /// <summary>
    ///     Side-effecting dependency types, including the query mediator.
    /// </summary>
    /// <remarks>
    ///     LB1003 reads <see cref="QueryHandlerImpureDependencyMetadataNames" /> instead, which excludes the query
    ///     mediator. This list keeps the full set for rules that treat any mediation as an impurity.
    /// </remarks>
    internal static readonly ImmutableArray<string> ImpureDependencyMetadataNames =
    [
        "LiteBus.Commands.Abstractions.ICommandMediator",
        "LiteBus.Commands.Abstractions.ICommandBatchMediator",
        "LiteBus.Events.Abstractions.IEventMediator",
        "LiteBus.Queries.Abstractions.IQueryMediator",
        "LiteBus.Inbox.Abstractions.IInbox",
        "LiteBus.Inbox.Abstractions.ITransactionalInbox",
        "LiteBus.Inbox.Abstractions.ITransactionalInbox`1",
        "LiteBus.Inbox.Abstractions.IInboxStore",
        "LiteBus.Inbox.Abstractions.ITransactionalInboxStore",
        "LiteBus.Outbox.Abstractions.IOutbox",
        "LiteBus.Outbox.Abstractions.ITransactionalOutbox",
        "LiteBus.Outbox.Abstractions.ITransactionalOutbox`1",
        "LiteBus.Outbox.Abstractions.IOutboxStore",
        "LiteBus.Outbox.Abstractions.ITransactionalOutboxStore",
        "LiteBus.Transport.Abstractions.ITransportPublisher"
    ];

    /// <summary>
    ///     Side-effecting dependency types forbidden in query handlers by LB1003.
    /// </summary>
    /// <remarks>
    ///     <c>IQueryMediator</c> stays out of this list: a nested query reads through the provider's own pipeline
    ///     without a side effect, so query handlers may depend on it. Commands, events, inbox, outbox and transport
    ///     publishing stay forbidden.
    /// </remarks>
    internal static readonly ImmutableArray<string> QueryHandlerImpureDependencyMetadataNames =
        ImpureDependencyMetadataNames.Remove("LiteBus.Queries.Abstractions.IQueryMediator");

    internal static INamedTypeSymbol? GetType(Compilation compilation, string metadataName)
    {
        return LiteBusCompilationCache.Get(compilation).GetTypeByMetadataName(metadataName);
    }

    internal static bool Implements(INamedTypeSymbol type, INamedTypeSymbol? baseType)
    {
        if (baseType is null)
        {
            return false;
        }

        foreach (var candidate in type.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, baseType))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool ImplementsGenericInterface(
        INamedTypeSymbol type,
        Compilation compilation,
        string interfaceMetadataName)
    {
        var expected = LiteBusCompilationCache.Get(compilation).GetTypeByMetadataName(interfaceMetadataName);

        if (expected is null)
        {
            return false;
        }

        foreach (var candidate in type.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, expected))
            {
                return true;
            }
        }

        return false;
    }

    internal static string GetMetadataName(INamedTypeSymbol symbol)
    {
        if (symbol.ContainingType is not null)
        {
            return GetMetadataName(symbol.ContainingType) + "+" + symbol.MetadataName;
        }

        if (symbol.ContainingNamespace is { IsGlobalNamespace: false } containingNamespace)
        {
            return containingNamespace.ToDisplayString() + "." + symbol.MetadataName;
        }

        return symbol.MetadataName;
    }

    internal static INamedTypeSymbol RetargetToCompilation(Compilation compilation, INamedTypeSymbol symbol)
    {
        if (SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, compilation.Assembly) &&
            !symbol.IsGenericType)
        {
            return symbol;
        }

        var metadataName = GetMetadataName(symbol);
        var retargeted = LiteBusCompilationCache.Get(compilation).GetTypeByMetadataName(metadataName);

        return retargeted ?? symbol;
    }

    internal static Location GetDiagnosticLocation(Compilation compilation, Location location)
    {
        if (location.SourceTree is not null && compilation.ContainsSyntaxTree(location.SourceTree))
        {
            return location;
        }

        return Location.None;
    }
}
