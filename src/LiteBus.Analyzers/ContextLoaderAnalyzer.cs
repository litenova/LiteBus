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

    private static bool IsContextLoaderContract(INamedTypeSymbol originalDefinition, LiteBusKnownSymbols symbols)
    {
        return (symbols.IMessageContextLoader is not null && SymbolEqualityComparer.Default.Equals(originalDefinition, symbols.IMessageContextLoader)) ||
               (symbols.ICommandContextLoader is not null && SymbolEqualityComparer.Default.Equals(originalDefinition, symbols.ICommandContextLoader)) ||
               (symbols.IQueryContextLoader is not null && SymbolEqualityComparer.Default.Equals(originalDefinition, symbols.IQueryContextLoader)) ||
               (symbols.IEventContextLoader is not null && SymbolEqualityComparer.Default.Equals(originalDefinition, symbols.IEventContextLoader));
    }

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

    private static bool IsReferenceType(ITypeSymbol type)
    {
        return type is ITypeParameterSymbol typeParameter
            ? typeParameter.HasReferenceTypeConstraint
            : type.IsReferenceType;
    }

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
