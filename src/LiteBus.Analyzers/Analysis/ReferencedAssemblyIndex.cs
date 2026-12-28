using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Holds the handler, message, definition, and custom-shortcut facts discovered by a single traversal of all
///     eligible referenced assemblies for one compilation.
/// </summary>
/// <remarks>
///     Built lazily inside compilation-end actions via <see cref="LiteBusCompilationCache.GetReferencedAssemblyIndex" />
///     so per-file IDE analysis never walks referenced assemblies and compilation-end rules never re-walk them.
/// </remarks>
internal sealed class ReferencedAssemblyIndex
{
    internal ImmutableArray<HandlerRegistration> Handlers { get; }

    internal ImmutableArray<INamedTypeSymbol> OpenGenericCommandHandlers { get; }

    internal ImmutableArray<INamedTypeSymbol> OpenGenericQueryHandlers { get; }

    internal ImmutableArray<INamedTypeSymbol> OpenGenericStreamQueryHandlers { get; }

    internal ImmutableArray<INamedTypeSymbol> CommandMessages { get; }

    internal ImmutableArray<INamedTypeSymbol> QueryMessages { get; }

    internal ImmutableArray<INamedTypeSymbol> StreamQueryMessages { get; }

    internal ImmutableDictionary<ITypeSymbol, ImmutableHashSet<INamedTypeSymbol>> KeyedDefinitionsByValueType { get; }

    internal ImmutableArray<(INamedTypeSymbol Definition, INamedTypeSymbol Described)> DescribingDefinitions { get; }

    internal bool HasCatalogSource { get; }

    internal ImmutableHashSet<INamedTypeSymbol> CustomTypedShortcutMessages { get; }

    internal ImmutableArray<ContextLoaderRegistration> ContextLoaders { get; }

    internal int ScannedAssemblyCount { get; }

    private ReferencedAssemblyIndex(
        ImmutableArray<HandlerRegistration> handlers,
        ImmutableArray<INamedTypeSymbol> openGenericCommandHandlers,
        ImmutableArray<INamedTypeSymbol> openGenericQueryHandlers,
        ImmutableArray<INamedTypeSymbol> openGenericStreamQueryHandlers,
        ImmutableArray<INamedTypeSymbol> commandMessages,
        ImmutableArray<INamedTypeSymbol> queryMessages,
        ImmutableArray<INamedTypeSymbol> streamQueryMessages,
        ImmutableDictionary<ITypeSymbol, ImmutableHashSet<INamedTypeSymbol>> keyedDefinitionsByValueType,
        ImmutableArray<(INamedTypeSymbol Definition, INamedTypeSymbol Described)> describingDefinitions,
        bool hasCatalogSource,
        ImmutableHashSet<INamedTypeSymbol> customTypedShortcutMessages,
        ImmutableArray<ContextLoaderRegistration> contextLoaders,
        int scannedAssemblyCount)
    {
        Handlers = handlers;
        OpenGenericCommandHandlers = openGenericCommandHandlers;
        OpenGenericQueryHandlers = openGenericQueryHandlers;
        OpenGenericStreamQueryHandlers = openGenericStreamQueryHandlers;
        CommandMessages = commandMessages;
        QueryMessages = queryMessages;
        StreamQueryMessages = streamQueryMessages;
        KeyedDefinitionsByValueType = keyedDefinitionsByValueType;
        DescribingDefinitions = describingDefinitions;
        HasCatalogSource = hasCatalogSource;
        CustomTypedShortcutMessages = customTypedShortcutMessages;
        ContextLoaders = contextLoaders;
        ScannedAssemblyCount = scannedAssemblyCount;
    }

    internal ImmutableArray<INamedTypeSymbol> OpenGenericHandlersFor(MessageKind kind)
    {
        return kind switch
        {
            MessageKind.Command => OpenGenericCommandHandlers,
            MessageKind.Query => OpenGenericQueryHandlers,
            MessageKind.StreamQuery => OpenGenericStreamQueryHandlers,
            _ => OpenGenericQueryHandlers
        };
    }

    internal ImmutableArray<INamedTypeSymbol> MessagesFor(MessageKind kind)
    {
        return kind switch
        {
            MessageKind.Command => CommandMessages,
            MessageKind.Query => QueryMessages,
            MessageKind.StreamQuery => StreamQueryMessages,
            _ => QueryMessages
        };
    }

    internal static ReferencedAssemblyIndex Build(
        Compilation compilation,
        LiteBusKnownSymbols symbols,
        ImmutableArray<IAssemblySymbol> assemblies,
        CancellationToken cancellationToken)
    {
        var handlers = ImmutableArray.CreateBuilder<HandlerRegistration>();
        var openCommandHandlers = ImmutableArray.CreateBuilder<INamedTypeSymbol>();
        var openQueryHandlers = ImmutableArray.CreateBuilder<INamedTypeSymbol>();
        var openStreamQueryHandlers = ImmutableArray.CreateBuilder<INamedTypeSymbol>();
        var commandMessages = new List<INamedTypeSymbol>();
        var queryMessages = new List<INamedTypeSymbol>();
        var streamQueryMessages = new List<INamedTypeSymbol>();
        var keyedDefinitions = new Dictionary<ITypeSymbol, ImmutableHashSet<INamedTypeSymbol>.Builder>(SymbolEqualityComparer.Default);
        var describingDefinitions = ImmutableArray.CreateBuilder<(INamedTypeSymbol Definition, INamedTypeSymbol Described)>();
        var customShortcuts = ImmutableHashSet.CreateBuilder<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var contextLoaders = ImmutableArray.CreateBuilder<ContextLoaderRegistration>();
        var hasCatalogSource = false;

        var declarations = symbols.Declarations;
        var namespaces = new Stack<INamespaceSymbol>();
        var types = new Stack<INamedTypeSymbol>();

        foreach (var assembly in assemblies)
        {
            cancellationToken.ThrowIfCancellationRequested();

            foreach (var module in assembly.Modules)
            {
                namespaces.Push(module.GlobalNamespace);

                while (namespaces.Count > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var currentNamespace = namespaces.Pop();

                    foreach (var member in currentNamespace.GetMembers())
                    {
                        if (member is INamespaceSymbol nestedNamespace)
                        {
                            namespaces.Push(nestedNamespace);
                        }
                        else if (member is INamedTypeSymbol namedType)
                        {
                            types.Push(namedType);

                            while (types.Count > 0)
                            {
                                var currentType = types.Pop();
                                IndexType(
                                    compilation,
                                    symbols,
                                    declarations,
                                    currentType,
                                    handlers,
                                    openCommandHandlers,
                                    openQueryHandlers,
                                    openStreamQueryHandlers,
                                    commandMessages,
                                    queryMessages,
                                    streamQueryMessages,
                                    keyedDefinitions,
                                    describingDefinitions,
                                    customShortcuts,
                                    contextLoaders,
                                    ref hasCatalogSource);

                                foreach (var nestedType in currentType.GetTypeMembers())
                                {
                                    types.Push(nestedType);
                                }
                            }
                        }
                    }
                }
            }
        }

        var keyedBuilder = ImmutableDictionary.CreateBuilder<ITypeSymbol, ImmutableHashSet<INamedTypeSymbol>>(SymbolEqualityComparer.Default);

        foreach (var entry in keyedDefinitions)
        {
            keyedBuilder[entry.Key] = entry.Value.ToImmutable();
        }

        return new ReferencedAssemblyIndex(
            handlers.ToImmutable(),
            openCommandHandlers.ToImmutable(),
            openQueryHandlers.ToImmutable(),
            openStreamQueryHandlers.ToImmutable(),
            SortMessages(commandMessages),
            SortMessages(queryMessages),
            SortMessages(streamQueryMessages),
            keyedBuilder.ToImmutable(),
            describingDefinitions.ToImmutable(),
            hasCatalogSource,
            customShortcuts.ToImmutable(),
            contextLoaders.ToImmutable(),
            assemblies.Length);
    }

    private static void IndexType(
        Compilation compilation,
        LiteBusKnownSymbols symbols,
        DeclarationSymbols declarations,
        INamedTypeSymbol type,
        ImmutableArray<HandlerRegistration>.Builder handlers,
        ImmutableArray<INamedTypeSymbol>.Builder openCommandHandlers,
        ImmutableArray<INamedTypeSymbol>.Builder openQueryHandlers,
        ImmutableArray<INamedTypeSymbol>.Builder openStreamQueryHandlers,
        List<INamedTypeSymbol> commandMessages,
        List<INamedTypeSymbol> queryMessages,
        List<INamedTypeSymbol> streamQueryMessages,
        Dictionary<ITypeSymbol, ImmutableHashSet<INamedTypeSymbol>.Builder> keyedDefinitions,
        ImmutableArray<(INamedTypeSymbol Definition, INamedTypeSymbol Described)>.Builder describingDefinitions,
        ImmutableHashSet<INamedTypeSymbol>.Builder customShortcuts,
        ImmutableArray<ContextLoaderRegistration>.Builder contextLoaders,
        ref bool hasCatalogSource)
    {
        var interfaces = type.AllInterfaces;

        if (interfaces.IsEmpty)
        {
            return;
        }

        var isNonInterface = type.TypeKind != TypeKind.Interface;
        var isAnalyzableMessage = MessageAnalysis.IsAnalyzableMessageType(type);
        var isOpenGeneric = isNonInterface && HandlerAnalysis.IsGenericTypeDefinition(type);

        var isCommand = false;
        var isQuery = false;
        var isStreamQuery = false;
        var hasBareCommandOpenHandler = false;
        var hasBareQueryOpenHandler = false;
        var hasBareStreamQueryOpenHandler = false;
        List<(ITypeSymbol MessageType, ITypeSymbol ContextType)>? seenLoaderPairs = null;

        foreach (var iface in interfaces)
        {
            var original = iface.OriginalDefinition;

            if (isNonInterface)
            {
                var pipeline = symbols.TryGetHandlerPipeline(iface);

                if (pipeline is not null && iface.TypeArguments.Length > 0)
                {
                    handlers.Add(new HandlerRegistration(type, iface.TypeArguments[0], pipeline, Location.None));

                    if (isOpenGeneric && iface.TypeArguments[0].TypeKind == TypeKind.TypeParameter)
                    {
                        if ((symbols.ICommandHandler is not null && SymbolEqualityComparer.Default.Equals(original, symbols.ICommandHandler)) ||
                            (symbols.ICommandHandlerWithResult is not null && SymbolEqualityComparer.Default.Equals(original, symbols.ICommandHandlerWithResult)))
                        {
                            hasBareCommandOpenHandler = true;
                        }
                        else if (symbols.IQueryHandler is not null && SymbolEqualityComparer.Default.Equals(original, symbols.IQueryHandler))
                        {
                            hasBareQueryOpenHandler = true;
                        }
                        else if (symbols.IStreamQueryHandler is not null && SymbolEqualityComparer.Default.Equals(original, symbols.IStreamQueryHandler))
                        {
                            hasBareStreamQueryOpenHandler = true;
                        }
                    }
                }

                if (symbols.IMessageShortcutTyped is not null &&
                    SymbolEqualityComparer.Default.Equals(original, symbols.IMessageShortcutTyped) &&
                    iface.TypeArguments.Length == 2 &&
                    iface.TypeArguments[0] is INamedTypeSymbol shortcutMessage &&
                    !IsBuiltInIdempotencyShortcut(type))
                {
                    customShortcuts.Add(shortcutMessage);
                }

                if (!type.IsAbstract &&
                    iface.TypeArguments.Length == 2 &&
                    IsContextLoaderContract(original, symbols) &&
                    TryAddLoaderPair(ref seenLoaderPairs, iface.TypeArguments[0], iface.TypeArguments[1]))
                {
                    contextLoaders.Add(new ContextLoaderRegistration(
                        type,
                        iface.TypeArguments[0],
                        iface.TypeArguments[1],
                        Location.None));
                }
            }

            if (isAnalyzableMessage)
            {
                if ((symbols.ICommand is not null && SymbolEqualityComparer.Default.Equals(original, symbols.ICommand)) ||
                    (symbols.ICommandWithResult is not null && SymbolEqualityComparer.Default.Equals(original, symbols.ICommandWithResult)))
                {
                    isCommand = true;
                }
                else if (symbols.IStreamQuery is not null && SymbolEqualityComparer.Default.Equals(original, symbols.IStreamQuery))
                {
                    isStreamQuery = true;
                }
                else if ((symbols.IQuery is not null && SymbolEqualityComparer.Default.Equals(original, symbols.IQuery)) ||
                         (symbols.IQueryWithResult is not null && SymbolEqualityComparer.Default.Equals(original, symbols.IQueryWithResult)))
                {
                    isQuery = true;
                }
            }

            if (declarations.CatalogSourceContract is not null &&
                SymbolEqualityComparer.Default.Equals(iface, declarations.CatalogSourceContract))
            {
                hasCatalogSource = true;
            }

            if (iface.IsGenericType)
            {
                if (declarations.DefinitionContract is not null &&
                    SymbolEqualityComparer.Default.Equals(original, declarations.DefinitionContract) &&
                    iface.TypeArguments.Length == 2 &&
                    iface.TypeArguments[0] is INamedTypeSymbol described)
                {
                    var valueType = iface.TypeArguments[1];

                    if (!keyedDefinitions.TryGetValue(valueType, out var set))
                    {
                        set = ImmutableHashSet.CreateBuilder<INamedTypeSymbol>(SymbolEqualityComparer.Default);
                        keyedDefinitions[valueType] = set;
                    }

                    set.Add(described);
                }
                else if (declarations.DescribingContract is not null &&
                         declarations.Declarations is not null &&
                         SymbolEqualityComparer.Default.Equals(original, declarations.DescribingContract) &&
                         iface.TypeArguments.Length == 1 &&
                         iface.TypeArguments[0] is INamedTypeSymbol describedByBody)
                {
                    describingDefinitions.Add((type, describedByBody));
                }
            }
        }

        if (isCommand)
        {
            commandMessages.Add(type);
        }

        if (isStreamQuery)
        {
            streamQueryMessages.Add(type);
        }
        else if (isQuery)
        {
            queryMessages.Add(type);
        }

        if (hasBareCommandOpenHandler)
        {
            openCommandHandlers.Add(LiteBusSymbols.RetargetToCompilation(compilation, type));
        }

        if (hasBareQueryOpenHandler)
        {
            openQueryHandlers.Add(LiteBusSymbols.RetargetToCompilation(compilation, type));
        }

        if (hasBareStreamQueryOpenHandler)
        {
            openStreamQueryHandlers.Add(LiteBusSymbols.RetargetToCompilation(compilation, type));
        }
    }

    private static bool IsContextLoaderContract(INamedTypeSymbol originalDefinition, LiteBusKnownSymbols symbols)
    {
        return (symbols.IMessageContextLoader is not null && SymbolEqualityComparer.Default.Equals(originalDefinition, symbols.IMessageContextLoader)) ||
               (symbols.ICommandContextLoader is not null && SymbolEqualityComparer.Default.Equals(originalDefinition, symbols.ICommandContextLoader)) ||
               (symbols.IQueryContextLoader is not null && SymbolEqualityComparer.Default.Equals(originalDefinition, symbols.IQueryContextLoader)) ||
               (symbols.IEventContextLoader is not null && SymbolEqualityComparer.Default.Equals(originalDefinition, symbols.IEventContextLoader));
    }

    private static bool TryAddLoaderPair(
        ref List<(ITypeSymbol MessageType, ITypeSymbol ContextType)>? seen,
        ITypeSymbol messageType,
        ITypeSymbol contextType)
    {
        seen ??= new List<(ITypeSymbol, ITypeSymbol)>(1);

        foreach (var existing in seen)
        {
            if (SymbolEqualityComparer.Default.Equals(existing.MessageType, messageType) &&
                SymbolEqualityComparer.Default.Equals(existing.ContextType, contextType))
            {
                return false;
            }
        }

        seen.Add((messageType, contextType));
        return true;
    }

    private static bool IsBuiltInIdempotencyShortcut(INamedTypeSymbol type)
    {
        return string.Equals(type.Name, "IdempotentCommandShortcut", StringComparison.Ordinal) &&
               type.ContainingAssembly.Name.StartsWith("LiteBus", StringComparison.Ordinal);
    }

    private static ImmutableArray<INamedTypeSymbol> SortMessages(List<INamedTypeSymbol> messages)
    {
        if (messages.Count == 0)
        {
            return ImmutableArray<INamedTypeSymbol>.Empty;
        }

        var keyed = new (INamedTypeSymbol Symbol, string AssemblyName, string MetadataName)[messages.Count];

        for (var index = 0; index < messages.Count; index++)
        {
            var symbol = messages[index];
            keyed[index] = (symbol, symbol.ContainingAssembly.Name, LiteBusSymbols.GetMetadataName(symbol));
        }

        Array.Sort(keyed, static (left, right) =>
        {
            var assemblyOrder = StringComparer.Ordinal.Compare(left.AssemblyName, right.AssemblyName);
            return assemblyOrder != 0
                ? assemblyOrder
                : StringComparer.Ordinal.Compare(left.MetadataName, right.MetadataName);
        });

        var builder = ImmutableArray.CreateBuilder<INamedTypeSymbol>(keyed.Length);

        for (var index = 0; index < keyed.Length; index++)
        {
            builder.Add(keyed[index].Symbol);
        }

        return builder.ToImmutable();
    }
}
