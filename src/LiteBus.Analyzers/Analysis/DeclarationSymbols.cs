using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     The well-known declaration symbols for one compilation, resolved once at compilation start.
/// </summary>
internal sealed class DeclarationSymbols
{
    private const string CommandMessageMetadataName = "LiteBus.Commands.Abstractions.ICommand";

    private const string CommandWithResultMetadataName = "LiteBus.Commands.Abstractions.ICommand`1";

    private const string QueryMessageMetadataName = "LiteBus.Queries.Abstractions.IQuery";

    private const string QueryWithResultMetadataName = "LiteBus.Queries.Abstractions.IQuery`1";

    private const string StreamQueryMessageMetadataName = "LiteBus.Queries.Abstractions.IStreamQuery`1";

    private const string MessageDefinitionMetadataName = "LiteBus.Messaging.Abstractions.IMessageDefinition`2";

    private const string DescribingDefinitionMetadataName = "LiteBus.Messaging.Abstractions.IMessageDefinition`1";

    private const string MessageDeclarationsMetadataName = "LiteBus.Messaging.Abstractions.IMessageDeclarations";

    private const string CatalogSourceMetadataName = "LiteBus.Messaging.Abstractions.IMultiMessageDefinition";

    private const string DeclarationCatalogMetadataName = "LiteBus.Messaging.Abstractions.IMessageDeclarationCatalog";

    private const string AuditDeclarationMetadataName = "LiteBus.Auditing.Abstractions.AuditDeclaration";

    private const string AuthorizationDeclarationMetadataName = "LiteBus.Messaging.Abstractions.AuthorizationDeclaration";

    private const string MessageDeclarationAttributeMetadataName =
        "LiteBus.Messaging.Abstractions.MessageDeclarationAttribute";

    private const string DeclarationExemptAttributeMetadataName =
        "LiteBus.Messaging.Abstractions.DeclarationExemptAttribute";

    private const string CommandHandlerMetadataName = "LiteBus.Commands.Abstractions.ICommandHandler`1";

    private const string CommandHandlerWithResultMetadataName = "LiteBus.Commands.Abstractions.ICommandHandler`2";

    private const string QueryHandlerMetadataName = "LiteBus.Queries.Abstractions.IQueryHandler`2";

    private const string StreamQueryHandlerMetadataName = "LiteBus.Queries.Abstractions.IStreamQueryHandler`2";

    internal DeclarationSymbols(Compilation compilation)
    {
        CommandMarkers = CollectMarkers(
            compilation.GetTypeByMetadataName(CommandMessageMetadataName),
            compilation.GetTypeByMetadataName(CommandWithResultMetadataName));
        QueryMarkers = CollectMarkers(
            compilation.GetTypeByMetadataName(QueryMessageMetadataName),
            compilation.GetTypeByMetadataName(QueryWithResultMetadataName));
        StreamQueryMarkers = CollectMarkers(
            compilation.GetTypeByMetadataName(StreamQueryMessageMetadataName));
        DefinitionContract = compilation.GetTypeByMetadataName(MessageDefinitionMetadataName);
        DescribingContract = compilation.GetTypeByMetadataName(DescribingDefinitionMetadataName);
        Declarations = compilation.GetTypeByMetadataName(MessageDeclarationsMetadataName);
        CatalogSourceContract = compilation.GetTypeByMetadataName(CatalogSourceMetadataName);
        DeclarationCatalog = compilation.GetTypeByMetadataName(DeclarationCatalogMetadataName);
        AuditDeclaration = compilation.GetTypeByMetadataName(AuditDeclarationMetadataName);
        AuthorizationDeclaration = compilation.GetTypeByMetadataName(AuthorizationDeclarationMetadataName);
        MessageDeclarationAnnotation = compilation.GetTypeByMetadataName(MessageDeclarationAttributeMetadataName);
        DeclarationExempt = compilation.GetTypeByMetadataName(DeclarationExemptAttributeMetadataName);
        CommandHandlers = CollectMarkers(
            compilation.GetTypeByMetadataName(CommandHandlerMetadataName),
            compilation.GetTypeByMetadataName(CommandHandlerWithResultMetadataName));
        QueryHandlers = CollectMarkers(
            compilation.GetTypeByMetadataName(QueryHandlerMetadataName));
        StreamQueryHandlers = CollectMarkers(
            compilation.GetTypeByMetadataName(StreamQueryHandlerMetadataName));
    }

    internal ImmutableArray<INamedTypeSymbol> CommandMarkers { get; }

    internal ImmutableArray<INamedTypeSymbol> QueryMarkers { get; }

    internal ImmutableArray<INamedTypeSymbol> StreamQueryMarkers { get; }

    internal INamedTypeSymbol? DefinitionContract { get; }

    internal INamedTypeSymbol? DescribingContract { get; }

    internal INamedTypeSymbol? Declarations { get; }

    internal INamedTypeSymbol? CatalogSourceContract { get; }

    internal INamedTypeSymbol? DeclarationCatalog { get; }

    internal INamedTypeSymbol? AuditDeclaration { get; }

    internal INamedTypeSymbol? AuthorizationDeclaration { get; }

    internal INamedTypeSymbol? MessageDeclarationAnnotation { get; }

    internal INamedTypeSymbol? DeclarationExempt { get; }

    internal ImmutableArray<INamedTypeSymbol> CommandHandlers { get; }

    internal ImmutableArray<INamedTypeSymbol> QueryHandlers { get; }

    internal ImmutableArray<INamedTypeSymbol> StreamQueryHandlers { get; }

    internal bool HasMessageMarkers =>
        !CommandMarkers.IsEmpty || !QueryMarkers.IsEmpty || !StreamQueryMarkers.IsEmpty;

    internal ImmutableArray<INamedTypeSymbol> HandlersFor(MessageKind kind)
    {
        return kind switch
        {
            MessageKind.Command => CommandHandlers,
            MessageKind.Query => QueryHandlers,
            MessageKind.StreamQuery => StreamQueryHandlers,
            _ => QueryHandlers
        };
    }

    internal ImmutableArray<INamedTypeSymbol> MarkersFor(MessageKind kind)
    {
        return kind switch
        {
            MessageKind.Command => CommandMarkers,
            MessageKind.Query => QueryMarkers,
            MessageKind.StreamQuery => StreamQueryMarkers,
            _ => QueryMarkers
        };
    }

    private static ImmutableArray<INamedTypeSymbol> CollectMarkers(params INamedTypeSymbol?[] candidates)
    {
        var builder = ImmutableArray.CreateBuilder<INamedTypeSymbol>();

        foreach (var candidate in candidates)
        {
            if (candidate is not null)
            {
                builder.Add(candidate);
            }
        }

        return builder.ToImmutable();
    }
}
