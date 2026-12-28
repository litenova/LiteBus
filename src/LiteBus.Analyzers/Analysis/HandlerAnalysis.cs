using System;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Shared handler discovery helpers.
/// </summary>
internal static class HandlerAnalysis
{
    internal static readonly (string MetadataName, string Pipeline)[] HandlerInterfaceMap =
    [
        ("LiteBus.Commands.Abstractions.ICommandHandler`1", "command"),
        ("LiteBus.Commands.Abstractions.ICommandHandler`2", "command"),
        ("LiteBus.Events.Abstractions.IEventHandler`1", "event"),
        ("LiteBus.Queries.Abstractions.IQueryHandler`2", "query"),
        ("LiteBus.Queries.Abstractions.IStreamQueryHandler`2", "stream query"),
        ("LiteBus.Commands.Abstractions.ICommandPreHandler`1", "command pre-handler"),
        ("LiteBus.Events.Abstractions.IEventPreHandler`1", "event pre-handler"),
        ("LiteBus.Queries.Abstractions.IQueryPreHandler`1", "query pre-handler"),
        ("LiteBus.Commands.Abstractions.ICommandPostHandler`1", "command post-handler"),
        ("LiteBus.Events.Abstractions.IEventPostHandler`1", "event post-handler"),
        ("LiteBus.Queries.Abstractions.IQueryPostHandler`1", "query post-handler"),
        ("LiteBus.Commands.Abstractions.ICommandErrorHandler`1", "command error-handler"),
        ("LiteBus.Commands.Abstractions.ICommandErrorHandler`2", "command error-handler"),
        ("LiteBus.Events.Abstractions.IEventErrorHandler`1", "event error-handler"),
        ("LiteBus.Queries.Abstractions.IQueryErrorHandler`1", "query error-handler"),
        ("LiteBus.Queries.Abstractions.IQueryErrorHandler`2", "query error-handler"),
        ("LiteBus.Commands.Abstractions.ICommandPostHandler`2", "command post-handler"),
        ("LiteBus.Queries.Abstractions.IQueryPostHandler`2", "query post-handler"),
        ("LiteBus.Queries.Abstractions.IStreamQueryPostHandler`2", "stream query post-handler"),
        ("LiteBus.Commands.Abstractions.ICommandGuard`1", "command guard"),
        ("LiteBus.Queries.Abstractions.IQueryGuard`1", "query guard"),
        ("LiteBus.Events.Abstractions.IEventGuard`1", "event guard"),
        ("LiteBus.Commands.Abstractions.ICommandValidator`1", "command validator"),
        ("LiteBus.Queries.Abstractions.IQueryValidator`1", "query validator"),
        ("LiteBus.Events.Abstractions.IEventValidator`1", "event validator"),
        ("LiteBus.Commands.Abstractions.ICommandRefusalMapper`2", "command refusal-mapper"),
        ("LiteBus.Queries.Abstractions.IQueryRefusalMapper`2", "query refusal-mapper"),
        ("LiteBus.Queries.Abstractions.IStreamQueryRefusalMapper`2", "stream query refusal-mapper"),
        ("LiteBus.Commands.Abstractions.ICommandShortcut`1", "command shortcut"),
        ("LiteBus.Commands.Abstractions.ICommandShortcut`2", "command shortcut"),
        ("LiteBus.Queries.Abstractions.IQueryShortcut`2", "query shortcut"),
        ("LiteBus.Queries.Abstractions.IStreamQueryShortcut`2", "stream query shortcut"),
        ("LiteBus.Events.Abstractions.IEventShortcut`1", "event shortcut"),
        ("LiteBus.Commands.Abstractions.ICommandCompletionHandler`1", "command completion-handler"),
        ("LiteBus.Commands.Abstractions.ICommandCompletionHandler`2", "command completion-handler"),
        ("LiteBus.Queries.Abstractions.IQueryCompletionHandler`1", "query completion-handler"),
        ("LiteBus.Queries.Abstractions.IQueryCompletionHandler`2", "query completion-handler"),
        ("LiteBus.Events.Abstractions.IEventCompletionHandler`1", "event completion-handler"),
        ("LiteBus.Messaging.Abstractions.IMessageParser`2", "message parser"),
        ("LiteBus.Commands.Abstractions.ICommandParser`2", "command parser"),
        ("LiteBus.Queries.Abstractions.IQueryParser`2", "query parser"),
        ("LiteBus.Events.Abstractions.IEventParser`2", "event parser"),
        ("LiteBus.Messaging.Abstractions.IMessageContextLoader`2", "message context-loader"),
        ("LiteBus.Commands.Abstractions.ICommandContextLoader`2", "command context-loader"),
        ("LiteBus.Queries.Abstractions.IQueryContextLoader`2", "query context-loader"),
        ("LiteBus.Events.Abstractions.IEventContextLoader`2", "event context-loader")
    ];

    internal static int DistinctHandlerInterfaceMetadataNameCount =>
        HandlerInterfaceMap.Select(entry => entry.MetadataName).Distinct(StringComparer.Ordinal).Count();

    internal static bool AnyHandlerInterfaceResolves(LiteBusTypeCache typeCache)
    {
        typeCache.MarkHandlerMapUsed();
        return typeCache.Symbols.HasAnyHandlerInterface;
    }

    internal static bool AnyPipelineInterfaceResolves(LiteBusTypeCache typeCache, string pipeline)
    {
        typeCache.MarkHandlerMapUsed();
        return typeCache.Symbols.HasPipelineInterface(pipeline);
    }

    internal static bool ShouldScanReferencedAssembly(IAssemblySymbol assemblySymbol, IAssemblySymbol compilationAssembly)
    {
        if (SymbolEqualityComparer.Default.Equals(assemblySymbol, compilationAssembly))
        {
            return false;
        }

        var name = assemblySymbol.Name;

        return !name.StartsWith("System", StringComparison.Ordinal) &&
               !name.StartsWith("Microsoft", StringComparison.Ordinal) &&
               !name.StartsWith("netstandard", StringComparison.Ordinal) &&
               !name.StartsWith("LiteBus", StringComparison.Ordinal);
    }

    internal static string? GetPipeline(LiteBusTypeCache typeCache, INamedTypeSymbol handlerInterface)
    {
        typeCache.MarkHandlerMapUsed();
        return typeCache.Symbols.TryGetHandlerPipeline(handlerInterface);
    }

    internal static bool IsHandlerType(INamedTypeSymbol handlerType, Compilation compilation)
    {
        return IsHandlerType(handlerType, LiteBusCompilationCache.Get(compilation).Symbols);
    }

    internal static bool IsHandlerType(INamedTypeSymbol handlerType, LiteBusTypeCache typeCache)
    {
        typeCache.MarkHandlerMapUsed();
        return IsHandlerType(handlerType, typeCache.Symbols);
    }

    internal static bool IsHandlerType(INamedTypeSymbol handlerType, LiteBusKnownSymbols symbols)
    {
        if (!symbols.HasAnyHandlerInterface)
        {
            return false;
        }

        foreach (var handlerInterface in handlerType.AllInterfaces)
        {
            if (symbols.TryGetHandlerPipeline(handlerInterface) is not null)
            {
                return true;
            }
        }

        return false;
    }

    internal static string GetMessageTypeDisplay(ITypeSymbol messageType)
    {
        return messageType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
    }

    internal static bool IsUnsupportedOpenGenericHandler(INamedTypeSymbol handlerType, Compilation? compilation = null)
    {
        if (!handlerType.IsGenericType)
        {
            return false;
        }

        var openDefinition = IsGenericTypeDefinition(handlerType)
            ? handlerType
            : handlerType.OriginalDefinition;

        var symbols = compilation is null ? null : LiteBusCompilationCache.Get(compilation).Symbols;

        if (!UsesBareMessageTypeParameter(openDefinition, symbols))
        {
            return false;
        }

        return openDefinition.TypeParameters.Length switch
        {
            1 => false,

            // Two parameters are closable only when the handler implements a contract taking both, in which case the
            // second binds to the result type the message declares. A second parameter the handler invented, a
            // TContext or a TStore, has nothing to bind to.
            2 => !BindsBothParametersToATypedContract(openDefinition, symbols),
            _ => true
        };
    }

    /// <summary>
    ///     Determines whether an arity-2 handler implements a contract taking both of its type parameters, in order.
    /// </summary>
    /// <param name="openDefinition">The open generic handler type definition.</param>
    /// <param name="typeCache">Optional per-compilation type cache restricting matches to LiteBus handler interfaces.</param>
    /// <returns><see langword="true" /> when the second parameter binds to a result type rather than to nothing.</returns>
    /// <remarks>
    ///     The interface list is the transitive closure, so matching a two-argument handler contract covers both the
    ///     messaging-level shape and the axis shape that derives from it. When a type cache is supplied, only LiteBus
    ///     handler interfaces count so unrelated two-argument interfaces cannot mask an unsupported shape.
    /// </remarks>
    internal static bool BindsBothParametersToATypedContract(INamedTypeSymbol openDefinition, LiteBusTypeCache? typeCache = null)
    {
        return BindsBothParametersToATypedContract(openDefinition, typeCache?.Symbols);
    }

    internal static bool BindsBothParametersToATypedContract(INamedTypeSymbol openDefinition, LiteBusKnownSymbols? symbols)
    {
        var parameters = openDefinition.TypeParameters;

        foreach (var handlerInterface in openDefinition.AllInterfaces)
        {
            if (handlerInterface.TypeArguments.Length != 2)
            {
                continue;
            }

            if (symbols is not null && symbols.TryGetHandlerPipeline(handlerInterface) is null)
            {
                continue;
            }

            if (SymbolEqualityComparer.Default.Equals(handlerInterface.TypeArguments[0], parameters[0]) &&
                SymbolEqualityComparer.Default.Equals(handlerInterface.TypeArguments[1], parameters[1]))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool UsesBareMessageTypeParameter(INamedTypeSymbol openDefinition, LiteBusTypeCache? typeCache = null)
    {
        return UsesBareMessageTypeParameter(openDefinition, typeCache?.Symbols);
    }

    internal static bool UsesBareMessageTypeParameter(INamedTypeSymbol openDefinition, LiteBusKnownSymbols? symbols)
    {
        foreach (var handlerInterface in openDefinition.AllInterfaces)
        {
            if (handlerInterface.TypeArguments.Length == 0)
            {
                continue;
            }

            if (symbols is not null && symbols.TryGetHandlerPipeline(handlerInterface) is null)
            {
                continue;
            }

            if (handlerInterface.TypeArguments[0].TypeKind == TypeKind.TypeParameter)
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsGenericTypeDefinition(INamedTypeSymbol type)
    {
        return type is { IsGenericType: true } &&
               SymbolEqualityComparer.Default.Equals(type, type.OriginalDefinition);
    }

    internal static bool IsGenericTypeDefinition(ITypeSymbol type)
    {
        return type is INamedTypeSymbol namedType && IsGenericTypeDefinition(namedType);
    }
}
