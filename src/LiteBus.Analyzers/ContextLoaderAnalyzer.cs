using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports handlers injecting <c>IMessageContext&lt;TContext&gt;</c> when no context loader or multiple context
///     loaders match the requested <c>(TMessage, TContext)</c> pair.
/// </summary>
/// <remarks>
///     <para>
///         A main, post, or completion handler receives pre-loaded context through
///         <c>IMessageContext&lt;TContext&gt;</c> in its constructor. The container populates that carrier from a
///         registered <c>IMessageContextLoader&lt;TMessage, TContext&gt;</c> (or axis variant such as
///         <c>ICommandContextLoader&lt;TCommand, TContext&gt;</c>, <c>IQueryContextLoader&lt;TQuery, TContext&gt;</c>,
///         or <c>IEventContextLoader&lt;TEvent, TContext&gt;</c>).
///     </para>
///     <para>
///         When zero loaders match the message type (directly, by base class, or by marker interface), LB1033 is
///         reported. When more than one loader matches the same <c>(TMessage, TContext)</c> pair requested by a
///         handler, LB1034 is reported.
///     </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ContextLoaderAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    ///     Messaging-level main handler interface metadata names covered alongside axis-specific handler contracts.
    /// </summary>
    private static readonly string[] MessagingMainHandlerMetadataNames =
    [
        "LiteBus.Messaging.Abstractions.IAsyncMessageHandler`1",
        "LiteBus.Messaging.Abstractions.IAsyncMessageHandler`2",
        "LiteBus.Messaging.Abstractions.IMessageHandler`2",
        "LiteBus.Messaging.Abstractions.IStreamMessageHandler`2"
    ];

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.MissingContextLoader, DiagnosticDescriptors.DuplicateContextLoader];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(AnalyzeCompilationStart);
    }

    /// <summary>
    ///     Gathers handler context requests and context loader implementations for one compilation.
    /// </summary>
    /// <param name="context">The compilation start analysis context.</param>
    private static void AnalyzeCompilationStart(CompilationStartAnalysisContext context)
    {
        var cache = LiteBusCompilationCache.Get(context.Compilation);
        var symbols = cache.Symbols;

        var enrichedProjection = cache.GetTypeByMetadataName("LiteBus.Projections.Abstractions.IEnrichedProjection`4");
        var enrichedStatefulProjection = cache.GetTypeByMetadataName("LiteBus.Projections.Abstractions.IEnrichedStatefulProjection`4");

        if (symbols.IMessageContext is null && enrichedProjection is null && enrichedStatefulProjection is null)
        {
            return;
        }

        if (!symbols.HasAnyHandlerInterface && enrichedProjection is null && enrichedStatefulProjection is null)
        {
            return;
        }

        var messagingMainHandlers = ResolveTypes(cache, MessagingMainHandlerMetadataNames);
        var processedTypes = new ConcurrentDictionary<INamedTypeSymbol, byte>(SymbolEqualityComparer.Default);
        var sourceLoaders = new ConcurrentBag<ContextLoaderRegistration>();
        var requests = new ConcurrentBag<ContextRequest>();

        context.RegisterSymbolAction(
            symbolContext => AnalyzeNamedType(
                symbolContext,
                symbols,
                messagingMainHandlers,
                enrichedProjection,
                enrichedStatefulProjection,
                processedTypes,
                sourceLoaders,
                requests),
            SymbolKind.NamedType);

        context.RegisterCompilationEndAction(
            endContext => AnalyzeCompilationEnd(endContext, cache, sourceLoaders, requests));
    }

    /// <summary>
    ///     Resolves metadata names once per compilation.
    /// </summary>
    /// <param name="cache">The shared per-compilation cache.</param>
    /// <param name="metadataNames">The metadata names to resolve.</param>
    /// <returns>The resolved type symbols.</returns>
    private static ImmutableArray<INamedTypeSymbol> ResolveTypes(
        LiteBusCompilationCache cache,
        string[] metadataNames)
    {
        var builder = ImmutableArray.CreateBuilder<INamedTypeSymbol>();

        foreach (var metadataName in metadataNames)
        {
            var resolved = cache.GetTypeByMetadataName(metadataName);

            if (resolved is not null)
            {
                builder.Add(resolved);
            }
        }

        return builder.ToImmutable();
    }

    /// <summary>
    ///     Collects context loader registrations and handler <c>IMessageContext&lt;TContext&gt;</c> constructor
    ///     requests declared on one source type symbol.
    /// </summary>
    /// <param name="context">The symbol analysis context.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <param name="messagingMainHandlers">The resolved messaging-level main handler interfaces.</param>
    /// <param name="enrichedProjection">The resolved <c>IEnrichedProjection&lt;,,,&gt;</c> symbol, when referenced.</param>
    /// <param name="enrichedStatefulProjection">The resolved <c>IEnrichedStatefulProjection&lt;,,,&gt;</c> symbol, when referenced.</param>
    /// <param name="processedTypes">Tracks type symbols already inspected.</param>
    /// <param name="sourceLoaders">Collects context loaders declared in source.</param>
    /// <param name="requests">Collects context requests declared in source handler constructors.</param>
    private static void AnalyzeNamedType(
        SymbolAnalysisContext context,
        LiteBusKnownSymbols symbols,
        ImmutableArray<INamedTypeSymbol> messagingMainHandlers,
        INamedTypeSymbol? enrichedProjection,
        INamedTypeSymbol? enrichedStatefulProjection,
        ConcurrentDictionary<INamedTypeSymbol, byte> processedTypes,
        ConcurrentBag<ContextLoaderRegistration> sourceLoaders,
        ConcurrentBag<ContextRequest> requests)
    {
        if (context.Symbol is not INamedTypeSymbol typeSymbol ||
            typeSymbol.TypeKind == TypeKind.Interface ||
            typeSymbol.IsAbstract ||
            typeSymbol.AllInterfaces.IsEmpty ||
            !SymbolEqualityComparer.Default.Equals(typeSymbol.ContainingAssembly, context.Compilation.Assembly) ||
            !processedTypes.TryAdd(typeSymbol, 0))
        {
            return;
        }

        CollectContextLoaders(context.Compilation, typeSymbol, symbols, sourceLoaders);
        CollectEnrichedProjectionRequests(
            context.Compilation,
            typeSymbol,
            enrichedProjection,
            enrichedStatefulProjection,
            requests);

        if (symbols.IMessageContext is null)
        {
            return;
        }

        var handledMessages = GetHandledMessages(typeSymbol, symbols, messagingMainHandlers);

        if (handledMessages.Count == 0)
        {
            return;
        }

        var messageContextSymbol = symbols.IMessageContext;

        foreach (var constructor in typeSymbol.InstanceConstructors.Where(static candidate =>
                     candidate.DeclaredAccessibility == Accessibility.Public))
        {
            foreach (var parameter in constructor.Parameters)
            {
                if (parameter.Type is not INamedTypeSymbol namedParameter ||
                    !SymbolEqualityComparer.Default.Equals(namedParameter.OriginalDefinition, messageContextSymbol) ||
                    namedParameter.TypeArguments.Length != 1)
                {
                    continue;
                }

                var contextType = namedParameter.TypeArguments[0];
                var location = LiteBusSymbols.GetDiagnosticLocation(
                    context.Compilation,
                    parameter.Locations.FirstOrDefault() ??
                    typeSymbol.Locations.FirstOrDefault() ??
                    Location.None);

                foreach (var messageType in handledMessages)
                {
                    requests.Add(new ContextRequest(typeSymbol, messageType, contextType, location));
                }
            }
        }
    }

    /// <summary>
    ///     Records context requests declared by enriched stateless or stateful projection contracts on one source type.
    /// </summary>
    /// <param name="compilation">The compilation being analyzed.</param>
    /// <param name="typeSymbol">The concrete projection type symbol.</param>
    /// <param name="enrichedProjection">The resolved <c>IEnrichedProjection&lt;,,,&gt;</c> symbol, when referenced.</param>
    /// <param name="enrichedStatefulProjection">The resolved <c>IEnrichedStatefulProjection&lt;,,,&gt;</c> symbol, when referenced.</param>
    /// <param name="requests">Collects context requests declared by the type.</param>
    private static void CollectEnrichedProjectionRequests(
        Compilation compilation,
        INamedTypeSymbol typeSymbol,
        INamedTypeSymbol? enrichedProjection,
        INamedTypeSymbol? enrichedStatefulProjection,
        ConcurrentBag<ContextRequest> requests)
    {
        if (enrichedProjection is null && enrichedStatefulProjection is null)
        {
            return;
        }

        List<(ITypeSymbol MessageType, ITypeSymbol ContextType)>? seenPairs = null;
        Location? location = null;

        foreach (var candidate in typeSymbol.AllInterfaces)
        {
            if (candidate.TypeArguments.Length != 4)
            {
                continue;
            }

            var original = candidate.OriginalDefinition;
            var isEnriched =
                (enrichedProjection is not null && SymbolEqualityComparer.Default.Equals(original, enrichedProjection)) ||
                (enrichedStatefulProjection is not null && SymbolEqualityComparer.Default.Equals(original, enrichedStatefulProjection));

            if (!isEnriched)
            {
                continue;
            }

            var eventType = candidate.TypeArguments[2];
            var contextType = candidate.TypeArguments[3];

            if (!TryAddPair(ref seenPairs, eventType, contextType))
            {
                continue;
            }

            location ??= LiteBusSymbols.GetDiagnosticLocation(
                compilation,
                typeSymbol.Locations.FirstOrDefault(static candidateLocation => candidateLocation.IsInSource) ??
                typeSymbol.Locations.FirstOrDefault() ??
                Location.None);

            requests.Add(new ContextRequest(typeSymbol, eventType, contextType, location));
        }
    }

    /// <summary>
    ///     Records context loader interfaces implemented by a concrete source type, deduplicating base and axis
    ///     contracts for the same <c>(TMessage, TContext)</c> pair.
    /// </summary>
    /// <param name="compilation">The compilation being analyzed.</param>
    /// <param name="typeSymbol">The concrete loader type symbol.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <param name="sourceLoaders">Collects context loaders declared in source.</param>
    private static void CollectContextLoaders(
        Compilation compilation,
        INamedTypeSymbol typeSymbol,
        LiteBusKnownSymbols symbols,
        ConcurrentBag<ContextLoaderRegistration> sourceLoaders)
    {
        List<(ITypeSymbol MessageType, ITypeSymbol ContextType)>? seenPairs = null;
        Location? location = null;

        foreach (var candidate in typeSymbol.AllInterfaces)
        {
            if (candidate.TypeArguments.Length != 2)
            {
                continue;
            }

            var original = candidate.OriginalDefinition;

            if (!IsContextLoaderContract(original, symbols))
            {
                continue;
            }

            var messageType = candidate.TypeArguments[0];
            var contextType = candidate.TypeArguments[1];

            if (!TryAddPair(ref seenPairs, messageType, contextType))
            {
                continue;
            }

            location ??= LiteBusSymbols.GetDiagnosticLocation(
                compilation,
                typeSymbol.Locations.FirstOrDefault(static candidateLocation => candidateLocation.IsInSource) ??
                typeSymbol.Locations.FirstOrDefault() ??
                Location.None);

            sourceLoaders.Add(new ContextLoaderRegistration(typeSymbol, messageType, contextType, location));
        }
    }

    /// <summary>
    ///     Determines whether an open generic interface definition is a LiteBus context loader contract.
    /// </summary>
    /// <param name="originalDefinition">The open generic interface definition.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <returns><see langword="true" /> when the interface is a context loader contract; otherwise, <see langword="false" />.</returns>
    private static bool IsContextLoaderContract(INamedTypeSymbol originalDefinition, LiteBusKnownSymbols symbols)
    {
        return (symbols.IMessageContextLoader is not null && SymbolEqualityComparer.Default.Equals(originalDefinition, symbols.IMessageContextLoader)) ||
               (symbols.ICommandContextLoader is not null && SymbolEqualityComparer.Default.Equals(originalDefinition, symbols.ICommandContextLoader)) ||
               (symbols.IQueryContextLoader is not null && SymbolEqualityComparer.Default.Equals(originalDefinition, symbols.IQueryContextLoader)) ||
               (symbols.IEventContextLoader is not null && SymbolEqualityComparer.Default.Equals(originalDefinition, symbols.IEventContextLoader));
    }

    /// <summary>
    ///     Records a <c>(messageType, contextType)</c> pair once per loader type.
    /// </summary>
    /// <param name="seenPairs">The pairs already recorded on the loader type.</param>
    /// <param name="messageType">The loader message type argument.</param>
    /// <param name="contextType">The loader context type argument.</param>
    /// <returns><see langword="true" /> when the pair was not yet recorded; otherwise, <see langword="false" />.</returns>
    private static bool TryAddPair(
        ref List<(ITypeSymbol MessageType, ITypeSymbol ContextType)>? seenPairs,
        ITypeSymbol messageType,
        ITypeSymbol contextType)
    {
        seenPairs ??= new List<(ITypeSymbol, ITypeSymbol)>(1);

        foreach (var existing in seenPairs)
        {
            if (SymbolEqualityComparer.Default.Equals(existing.MessageType, messageType) &&
                SymbolEqualityComparer.Default.Equals(existing.ContextType, contextType))
            {
                return false;
            }
        }

        seenPairs.Add((messageType, contextType));
        return true;
    }

    /// <summary>
    ///     Gets the distinct target message types for which <paramref name="typeSymbol" /> implements a main, post,
    ///     or completion handler contract.
    /// </summary>
    /// <param name="typeSymbol">The candidate handler type symbol.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <param name="messagingMainHandlers">The resolved messaging-level main handler interfaces.</param>
    /// <returns>The distinct message type symbols in interface order.</returns>
    private static List<ITypeSymbol> GetHandledMessages(
        INamedTypeSymbol typeSymbol,
        LiteBusKnownSymbols symbols,
        ImmutableArray<INamedTypeSymbol> messagingMainHandlers)
    {
        var messages = new List<ITypeSymbol>();

        foreach (var candidate in typeSymbol.AllInterfaces)
        {
            if (candidate.TypeArguments.Length == 0)
            {
                continue;
            }

            if (!IsContextRequestHandlerContract(candidate, symbols, messagingMainHandlers))
            {
                continue;
            }

            var messageType = candidate.TypeArguments[0];

            if (!ContainsType(messages, messageType))
            {
                messages.Add(messageType);
            }
        }

        return messages;
    }

    /// <summary>
    ///     Determines whether an implemented interface is a main, post, or completion handler contract that may
    ///     inject <c>IMessageContext&lt;TContext&gt;</c>.
    /// </summary>
    /// <param name="handlerInterface">The implemented interface symbol.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <param name="messagingMainHandlers">The resolved messaging-level main handler interfaces.</param>
    /// <returns><see langword="true" /> when the interface is a main, post, or completion handler contract.</returns>
    private static bool IsContextRequestHandlerContract(
        INamedTypeSymbol handlerInterface,
        LiteBusKnownSymbols symbols,
        ImmutableArray<INamedTypeSymbol> messagingMainHandlers)
    {
        var pipeline = symbols.TryGetHandlerPipeline(handlerInterface);

        if (pipeline is "command"
            or "query"
            or "stream query"
            or "event"
            or "command post-handler"
            or "query post-handler"
            or "stream query post-handler"
            or "event post-handler"
            or "command completion-handler"
            or "query completion-handler"
            or "event completion-handler")
        {
            return true;
        }

        var original = handlerInterface.OriginalDefinition;

        foreach (var mainHandler in messagingMainHandlers)
        {
            if (SymbolEqualityComparer.Default.Equals(original, mainHandler))
            {
                return true;
            }
        }

        return (symbols.IMessagePostHandler is not null && SymbolEqualityComparer.Default.Equals(original, symbols.IMessagePostHandler)) ||
               (symbols.IMessagePostHandlerWithResult is not null && SymbolEqualityComparer.Default.Equals(original, symbols.IMessagePostHandlerWithResult)) ||
               (symbols.IMessageCompletionHandler is not null && SymbolEqualityComparer.Default.Equals(original, symbols.IMessageCompletionHandler)) ||
               (symbols.IMessageCompletionHandlerWithResult is not null && SymbolEqualityComparer.Default.Equals(original, symbols.IMessageCompletionHandlerWithResult));
    }

    /// <summary>
    ///     Determines whether a list already contains the given type symbol.
    /// </summary>
    /// <param name="types">The list of type symbols.</param>
    /// <param name="candidate">The candidate type symbol.</param>
    /// <returns><see langword="true" /> when <paramref name="candidate" /> is already present.</returns>
    private static bool ContainsType(List<ITypeSymbol> types, ITypeSymbol candidate)
    {
        foreach (var existing in types)
        {
            if (SymbolEqualityComparer.Default.Equals(existing, candidate))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Evaluates collected context requests against all available context loaders at compilation end.
    /// </summary>
    /// <param name="context">The compilation analysis context.</param>
    /// <param name="cache">The shared per-compilation cache.</param>
    /// <param name="sourceLoaders">The context loaders discovered in source.</param>
    /// <param name="requests">The context requests discovered in handler constructors.</param>
    private static void AnalyzeCompilationEnd(
        CompilationAnalysisContext context,
        LiteBusCompilationCache cache,
        ConcurrentBag<ContextLoaderRegistration> sourceLoaders,
        ConcurrentBag<ContextRequest> requests)
    {
        if (requests.IsEmpty)
        {
            return;
        }

        var order = CompilationEndOrdering.GetSyntaxTreeOrder(context.Compilation);
        var allLoaders = BuildOrderedLoaders(sourceLoaders, cache.GetReferencedAssemblyIndex(context.CancellationToken).ContextLoaders, order);

        var orderedRequests = requests
            .Select(request => (Request: request, Key: CompilationEndOrdering.GetOrderKey(request.Location, order)))
            .OrderBy(entry => entry.Key?.TreeIndex ?? int.MaxValue)
            .ThenBy(entry => entry.Key?.SpanStart ?? int.MaxValue)
            .ThenBy(entry => entry.Request.HandlerType.Name, StringComparer.Ordinal)
            .ThenBy(entry => HandlerAnalysis.GetMessageTypeDisplay(entry.Request.ContextType), StringComparer.Ordinal)
            .ThenBy(entry => HandlerAnalysis.GetMessageTypeDisplay(entry.Request.MessageType), StringComparer.Ordinal)
            .Select(entry => entry.Request)
            .ToList();

        foreach (var request in orderedRequests)
        {
            context.CancellationToken.ThrowIfCancellationRequested();

            var matches = FindMatchingLoaders(allLoaders, request.MessageType, request.ContextType, context.Compilation);
            var contextDisplay = HandlerAnalysis.GetMessageTypeDisplay(request.ContextType);
            var messageDisplay = HandlerAnalysis.GetMessageTypeDisplay(request.MessageType);

            if (matches.Count == 0)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    DiagnosticDescriptors.MissingContextLoader,
                    request.Location,
                    request.HandlerType.Name,
                    contextDisplay,
                    messageDisplay));
            }
            else if (matches.Count > 1)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    DiagnosticDescriptors.DuplicateContextLoader,
                    request.Location,
                    matches[0].LoaderType.Name,
                    matches[1].LoaderType.Name,
                    messageDisplay,
                    contextDisplay,
                    request.HandlerType.Name));
            }
        }
    }

    /// <summary>
    ///     Builds a deterministic list of all context loaders from source and eligible referenced assemblies.
    /// </summary>
    /// <param name="sourceLoaders">Context loaders declared in source.</param>
    /// <param name="referencedLoaders">Context loaders declared in referenced assemblies.</param>
    /// <param name="order">The compilation syntax tree order.</param>
    /// <returns>All distinct context loaders in deterministic order.</returns>
    private static List<ContextLoaderRegistration> BuildOrderedLoaders(
        ConcurrentBag<ContextLoaderRegistration> sourceLoaders,
        ImmutableArray<ContextLoaderRegistration> referencedLoaders,
        Dictionary<SyntaxTree, int> order)
    {
        var orderedSource = sourceLoaders
            .Select(loader => (Loader: loader, Key: CompilationEndOrdering.GetOrderKey(loader.Location, order)))
            .OrderBy(entry => entry.Key?.TreeIndex ?? int.MaxValue)
            .ThenBy(entry => entry.Key?.SpanStart ?? int.MaxValue)
            .ThenBy(entry => LiteBusSymbols.GetMetadataName(entry.Loader.LoaderType), StringComparer.Ordinal)
            .Select(entry => entry.Loader)
            .ToList();

        if (referencedLoaders.IsEmpty)
        {
            return orderedSource;
        }

        var sourceTypes = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);

        foreach (var loader in orderedSource)
        {
            sourceTypes.Add(loader.LoaderType);
        }

        var result = new List<ContextLoaderRegistration>(orderedSource.Count + referencedLoaders.Length);
        result.AddRange(orderedSource);

        foreach (var referenced in referencedLoaders)
        {
            if (!sourceTypes.Contains(referenced.LoaderType))
            {
                result.Add(referenced);
            }
        }

        return result;
    }

    /// <summary>
    ///     Finds all context loaders matching the requested <c>(TMessage, TContext)</c> pair.
    /// </summary>
    /// <param name="allLoaders">All discovered context loaders.</param>
    /// <param name="requestedMessage">The handler's message type.</param>
    /// <param name="requestedContext">The requested context type.</param>
    /// <param name="compilation">The compilation being analyzed.</param>
    /// <returns>Matching context loaders in deterministic order.</returns>
    private static List<ContextLoaderRegistration> FindMatchingLoaders(
        List<ContextLoaderRegistration> allLoaders,
        ITypeSymbol requestedMessage,
        ITypeSymbol requestedContext,
        Compilation compilation)
    {
        var matches = new List<ContextLoaderRegistration>();

        foreach (var loader in allLoaders)
        {
            if (LoaderMatches(loader, requestedMessage, requestedContext, compilation))
            {
                matches.Add(loader);
            }
        }

        return matches;
    }

    /// <summary>
    ///     Determines whether a context loader registration satisfies <c>(requestedMessage, requestedContext)</c>.
    /// </summary>
    /// <param name="loader">The candidate context loader.</param>
    /// <param name="requestedMessage">The handler's message type.</param>
    /// <param name="requestedContext">The requested context type.</param>
    /// <param name="compilation">The compilation being analyzed.</param>
    /// <returns><see langword="true" /> when the loader covers the pair; otherwise, <see langword="false" />.</returns>
    private static bool LoaderMatches(
        ContextLoaderRegistration loader,
        ITypeSymbol requestedMessage,
        ITypeSymbol requestedContext,
        Compilation compilation)
    {
        if (!HandlerAnalysis.IsGenericTypeDefinition(loader.LoaderType))
        {
            if (ContainsTypeParameter(loader.MessageType) || ContainsTypeParameter(loader.ContextType))
            {
                return false;
            }

            return SymbolEqualityComparer.Default.Equals(loader.ContextType, requestedContext) &&
                   IsMessageCovered(requestedMessage, loader.MessageType, compilation, visited: null);
        }

        var parameters = loader.LoaderType.TypeParameters;

        if (parameters.Length == 1 &&
            SymbolEqualityComparer.Default.Equals(loader.MessageType, parameters[0]) &&
            SymbolEqualityComparer.Default.Equals(loader.ContextType, requestedContext))
        {
            return SatisfiesConstraints(parameters[0], requestedMessage, [parameters[0]], [requestedMessage], compilation);
        }

        if (parameters.Length == 2 &&
            SymbolEqualityComparer.Default.Equals(loader.MessageType, parameters[0]) &&
            SymbolEqualityComparer.Default.Equals(loader.ContextType, parameters[1]))
        {
            ImmutableArray<ITypeSymbol> arguments = [requestedMessage, requestedContext];
            return SatisfiesConstraints(parameters[0], requestedMessage, parameters, arguments, compilation) &&
                   SatisfiesConstraints(parameters[1], requestedContext, parameters, arguments, compilation);
        }

        return false;
    }

    /// <summary>
    ///     Determines whether <paramref name="requestedMessage" /> is assignable to <paramref name="loaderMessageType" />.
    /// </summary>
    /// <param name="requestedMessage">The handler's message type.</param>
    /// <param name="loaderMessageType">The loader's target message type.</param>
    /// <param name="compilation">The compilation being analyzed.</param>
    /// <param name="visited">Tracks visited type parameters when following generic constraints.</param>
    /// <returns><see langword="true" /> when <paramref name="loaderMessageType" /> covers <paramref name="requestedMessage" />.</returns>
    private static bool IsMessageCovered(
        ITypeSymbol requestedMessage,
        ITypeSymbol loaderMessageType,
        Compilation compilation,
        HashSet<ITypeParameterSymbol>? visited)
    {
        if (SymbolEqualityComparer.Default.Equals(requestedMessage, loaderMessageType))
        {
            return true;
        }

        if (requestedMessage is ITypeParameterSymbol typeParameter)
        {
            visited ??= new HashSet<ITypeParameterSymbol>(SymbolEqualityComparer.Default);

            if (!visited.Add(typeParameter))
            {
                return false;
            }

            foreach (var constraint in typeParameter.ConstraintTypes)
            {
                if (IsMessageCovered(constraint, loaderMessageType, compilation, visited))
                {
                    return true;
                }
            }

            return false;
        }

        return compilation.ClassifyCommonConversion(requestedMessage, loaderMessageType).IsImplicit;
    }

    /// <summary>
    ///     Determines whether <paramref name="candidateType" /> satisfies the constraints of
    ///     <paramref name="typeParameter" /> after substituting <paramref name="parameters" /> with
    ///     <paramref name="arguments" />.
    /// </summary>
    /// <param name="typeParameter">The generic type parameter symbol.</param>
    /// <param name="candidateType">The candidate type bound to <paramref name="typeParameter" />.</param>
    /// <param name="parameters">The loader's generic type parameters.</param>
    /// <param name="arguments">The bound arguments corresponding to <paramref name="parameters" />.</param>
    /// <param name="compilation">The compilation being analyzed.</param>
    /// <returns><see langword="true" /> when all constraints are satisfied; otherwise, <see langword="false" />.</returns>
    private static bool SatisfiesConstraints(
        ITypeParameterSymbol typeParameter,
        ITypeSymbol candidateType,
        ImmutableArray<ITypeParameterSymbol> parameters,
        ImmutableArray<ITypeSymbol> arguments,
        Compilation compilation)
    {
        foreach (var constraint in typeParameter.ConstraintTypes)
        {
            var substituted = SubstituteArguments(constraint, parameters, arguments);

            if (!IsMessageCovered(candidateType, substituted, compilation, visited: null))
            {
                return false;
            }
        }

        if (typeParameter.HasReferenceTypeConstraint && !IsReferenceType(candidateType))
        {
            return false;
        }

        if (typeParameter.HasValueTypeConstraint && !candidateType.IsValueType)
        {
            return false;
        }

        if (typeParameter.HasUnmanagedTypeConstraint && !candidateType.IsUnmanagedType)
        {
            return false;
        }

        if (typeParameter.HasConstructorConstraint &&
            !candidateType.IsValueType &&
            !HasPublicParameterlessConstructor(candidateType))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    ///     Substitutes bound type arguments into a constraint type.
    /// </summary>
    /// <param name="type">The constraint type.</param>
    /// <param name="parameters">The generic type parameters being closed.</param>
    /// <param name="arguments">The bound type arguments.</param>
    /// <returns>The substituted type symbol.</returns>
    private static ITypeSymbol SubstituteArguments(
        ITypeSymbol type,
        ImmutableArray<ITypeParameterSymbol> parameters,
        ImmutableArray<ITypeSymbol> arguments)
    {
        for (var index = 0; index < parameters.Length; index++)
        {
            if (SymbolEqualityComparer.Default.Equals(type, parameters[index]))
            {
                return arguments[index];
            }
        }

        if (type is INamedTypeSymbol named &&
            named.IsGenericType &&
            !SymbolEqualityComparer.Default.Equals(named, named.ConstructedFrom))
        {
            var substituted = named.TypeArguments
                .Select(argument => SubstituteArguments(argument, parameters, arguments))
                .ToArray();

            for (var index = 0; index < substituted.Length; index++)
            {
                if (!SymbolEqualityComparer.Default.Equals(substituted[index], named.TypeArguments[index]))
                {
                    return named.ConstructedFrom.Construct(substituted);
                }
            }
        }

        return type;
    }

    /// <summary>
    ///     Determines whether a candidate type is known to be a reference type.
    /// </summary>
    /// <param name="type">The candidate type symbol.</param>
    /// <returns><see langword="true" /> when the type is a reference type; otherwise, <see langword="false" />.</returns>
    private static bool IsReferenceType(ITypeSymbol type)
    {
        return type is ITypeParameterSymbol typeParameter
            ? typeParameter.HasReferenceTypeConstraint
            : type.IsReferenceType;
    }

    /// <summary>
    ///     Determines whether a candidate type has a public parameterless instance constructor.
    /// </summary>
    /// <param name="candidateType">The candidate type symbol.</param>
    /// <returns><see langword="true" /> when a public parameterless constructor exists; otherwise, <see langword="false" />.</returns>
    private static bool HasPublicParameterlessConstructor(ITypeSymbol candidateType)
    {
        if (candidateType is ITypeParameterSymbol typeParameter)
        {
            return typeParameter.HasConstructorConstraint || typeParameter.HasValueTypeConstraint;
        }

        return candidateType is INamedTypeSymbol named &&
               named.InstanceConstructors.Any(static constructor =>
                   constructor.Parameters.IsEmpty &&
                   constructor.DeclaredAccessibility == Accessibility.Public);
    }

    /// <summary>
    ///     Determines whether a type contains any unresolved type parameter.
    /// </summary>
    /// <param name="type">The candidate type symbol.</param>
    /// <returns><see langword="true" /> when the type is or contains a type parameter; otherwise, <see langword="false" />.</returns>
    private static bool ContainsTypeParameter(ITypeSymbol type)
    {
        if (type is ITypeParameterSymbol)
        {
            return true;
        }

        if (type is INamedTypeSymbol named)
        {
            foreach (var argument in named.TypeArguments)
            {
                if (ContainsTypeParameter(argument))
                {
                    return true;
                }
            }
        }

        return type is IArrayTypeSymbol array && ContainsTypeParameter(array.ElementType);
    }

    /// <summary>
    ///     Describes one <c>IMessageContext&lt;TContext&gt;</c> constructor injection on a handler.
    /// </summary>
    /// <param name="HandlerType">The handler type symbol.</param>
    /// <param name="MessageType">The handled message type symbol.</param>
    /// <param name="ContextType">The requested context type symbol.</param>
    /// <param name="Location">The parameter diagnostic location.</param>
    private sealed record ContextRequest(
        INamedTypeSymbol HandlerType,
        ITypeSymbol MessageType,
        ITypeSymbol ContextType,
        Location Location);
}
