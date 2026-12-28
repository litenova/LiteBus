using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Shared helpers for durable contract registration discovery.
/// </summary>
internal static class ContractRegistrationAnalysis
{
    internal static bool IsExplicitlyRegistered(
        ITypeSymbol messageType,
        ImmutableHashSet<ITypeSymbol> registeredTypes,
        ImmutableHashSet<IAssemblySymbol> registeredAssemblies)
    {
        if (registeredTypes.Contains(messageType, SymbolEqualityComparer.Default))
        {
            return true;
        }

        return registeredAssemblies.Contains(messageType.ContainingAssembly, SymbolEqualityComparer.Default);
    }

    internal static string GetClosedRegistrationTypeDisplay(ITypeSymbol messageType)
    {
        if (messageType is INamedTypeSymbol { IsGenericType: true, TypeArguments.Length: > 0 } namedType &&
            !HandlerAnalysis.IsGenericTypeDefinition(namedType))
        {
            return namedType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
        }

        return messageType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
    }

    internal static bool HasMessageContractAttribute(ITypeSymbol messageType)
    {
        if (messageType is not INamedTypeSymbol namedType)
        {
            return false;
        }

        foreach (var attribute in namedType.GetAttributes())
        {
            if (attribute.AttributeClass?.Name == "MessageContractAttribute" &&
                attribute.AttributeClass.ContainingNamespace?.ToDisplayString() is
                    "LiteBus.Messaging.Abstractions" or "LiteBus.Analyzers")
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsDurableMessageType(ITypeSymbol messageType, Compilation compilation)
    {
        return LiteBusCompilationCache.Get(compilation).Symbols.IsDurableMessageType(messageType);
    }

    internal static bool AnyDurableMarkerResolves(Compilation compilation)
    {
        return LiteBusCompilationCache.Get(compilation).Symbols.HasAnyDurableMarker;
    }

    internal static bool IsRegisteredInAnotherAssembly(ITypeSymbol messageType, Compilation compilation)
    {
        var names = GetRegisteredInAssemblyNames(messageType.ContainingAssembly);

        return names.Count > 0 && !names.Contains(compilation.Assembly.Name);
    }

    internal static bool IsRegisteredInCurrentAssembly(IAssemblySymbol assembly, Compilation compilation)
    {
        return GetRegisteredInAssemblyNames(assembly).Contains(compilation.Assembly.Name);
    }

    internal static ImmutableHashSet<string> GetRegisteredInAssemblyNames(IAssemblySymbol assembly)
    {
        var builder = ImmutableHashSet.CreateBuilder<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var attribute in assembly.GetAttributes())
        {
            if (attribute.AttributeClass?.Name != "MessageContractsRegisteredInAttribute" ||
                attribute.AttributeClass.ContainingNamespace?.ToDisplayString() is not
                    ("LiteBus.Messaging.Abstractions" or "LiteBus.Analyzers"))
            {
                continue;
            }

            if (attribute.ConstructorArguments.Length == 0 ||
                attribute.ConstructorArguments[0].Value is not string assemblyName ||
                string.IsNullOrWhiteSpace(assemblyName))
            {
                continue;
            }

            builder.Add(assemblyName);
        }

        return builder.ToImmutable();
    }

    internal static bool CarriesRegisteredInAttribute(IAssemblySymbol assembly)
    {
        return GetRegisteredInAssemblyNames(assembly).Count > 0;
    }

    internal static ImmutableArray<INamedTypeSymbol> GetUnregisteredReferencedContracts(
        Compilation compilation,
        ImmutableHashSet<ITypeSymbol> registeredTypes,
        ImmutableHashSet<IAssemblySymbol> registeredAssemblies)
    {
        List<INamedTypeSymbol> unregistered = [];

        foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols
                     .OrderBy(candidate => candidate.Name, StringComparer.Ordinal))
        {
            if (!IsRegisteredInCurrentAssembly(assembly, compilation))
            {
                continue;
            }

            foreach (var type in GetDeclaredTypes(assembly))
            {
                if (type.TypeKind == TypeKind.TypeParameter ||
                    HandlerAnalysis.IsGenericTypeDefinition(type) ||
                    !HasMessageContractAttribute(type) ||
                    !IsDurableMessageType(type, compilation))
                {
                    continue;
                }

                if (IsExplicitlyRegistered(type, registeredTypes, registeredAssemblies))
                {
                    continue;
                }

                unregistered.Add(type);
            }
        }

        return unregistered
            .OrderBy(type => type.ContainingAssembly.Name, StringComparer.Ordinal)
            .ThenBy(type => LiteBusSymbols.GetMetadataName(type), StringComparer.Ordinal)
            .ToImmutableArray();
    }

    internal static IEnumerable<INamedTypeSymbol> GetDeclaredTypes(IAssemblySymbol assembly)
    {
        var namespaces = new Stack<INamespaceSymbol>();
        namespaces.Push(assembly.GlobalNamespace);

        while (namespaces.Count > 0)
        {
            var current = namespaces.Pop();

            foreach (var nested in current.GetNamespaceMembers())
            {
                namespaces.Push(nested);
            }

            foreach (var type in current.GetTypeMembers())
            {
                yield return type;

                foreach (var nestedType in GetNestedTypes(type))
                {
                    yield return nestedType;
                }
            }
        }
    }

    private static IEnumerable<INamedTypeSymbol> GetNestedTypes(INamedTypeSymbol type)
    {
        foreach (var nested in type.GetTypeMembers())
        {
            yield return nested;

            foreach (var descendant in GetNestedTypes(nested))
            {
                yield return descendant;
            }
        }
    }
}
