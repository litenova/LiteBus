using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Semantic helpers for inbox and outbox module builder configuration.
/// </summary>
/// <remarks>
///     Builder identity is decided against the symbols resolved once per compilation by
///     <see cref="LiteBusCompilationCache" /> and held in <see cref="LiteBusKnownSymbols" />, never by formatting a
///     type symbol or by resolving a metadata name on each invocation. A structural name and namespace check
///     remains as a fallback for a builder type declared in the analyzed source beside a referenced builder of the
///     same full name, where the invoked method symbol and the cached symbol name two distinct declarations.
/// </remarks>
internal static class ModuleConfigurationAnalysis
{
    /// <summary>
    ///     Determines whether the enclosing scope configures a dispatcher for the supplied processor enablement call.
    /// </summary>
    /// <param name="enableProcessorInvocation">The processor enablement invocation.</param>
    /// <param name="semanticModel">The semantic model.</param>
    /// <param name="symbols">The well-known symbols resolved once for the compilation.</param>
    /// <returns><see langword="true" /> when a dispatcher is configured in the same scope.</returns>
    internal static bool HasDispatcherConfigurationInScope(
        InvocationExpressionSyntax enableProcessorInvocation,
        SemanticModel semanticModel,
        LiteBusKnownSymbols symbols)
    {
        var scope = GetConfigurationScope(enableProcessorInvocation);
        var isInbox = IsProcessorEnablement(enableProcessorInvocation, semanticModel, true, symbols);

        foreach (var invocation in scope.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (ReferenceEquals(invocation, enableProcessorInvocation))
            {
                continue;
            }

            if (GetInvokedMethodName(invocation) is not (
                "UseInProcessDispatch"
                or "UseAmqpDispatch"
                or "UseInMemoryDispatch"
                or "UseAzureServiceBusDispatch"
                or "UseAwsSqsDispatch"
                or "UseKafkaDispatch"
                or "RegisterDispatcher"))
            {
                continue;
            }

            var method = semanticModel.GetSymbolInfo(invocation).Symbol as IMethodSymbol;

            if (method is null)
            {
                continue;
            }

            if (IsDispatcherRegistration(method, symbols, isInbox))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether the enclosing scope configures a dispatcher for the supplied processor enablement call.
    /// </summary>
    /// <param name="enableProcessorInvocation">The processor enablement invocation.</param>
    /// <param name="semanticModel">The semantic model.</param>
    /// <param name="compilation">The compilation being analyzed.</param>
    /// <returns><see langword="true" /> when a dispatcher is configured in the same scope.</returns>
    internal static bool HasDispatcherConfigurationInScope(
        InvocationExpressionSyntax enableProcessorInvocation,
        SemanticModel semanticModel,
        Compilation compilation)
    {
        return HasDispatcherConfigurationInScope(
            enableProcessorInvocation,
            semanticModel,
            LiteBusCompilationCache.Get(compilation).Symbols);
    }

    /// <summary>
    ///     Determines whether the enclosing scope enables the save-changes interceptor for transactional EF storage.
    /// </summary>
    /// <param name="enforceTransactionalInvocation">The transactional enforcement invocation.</param>
    /// <param name="semanticModel">The semantic model.</param>
    /// <param name="symbols">The well-known symbols resolved once for the compilation.</param>
    /// <returns><see langword="true" /> when the interceptor is enabled in the same scope.</returns>
    /// <remarks>
    ///     The interceptor counts only on the same storage axis (inbox or outbox) as the enforcement call. Each
    ///     builder enforces its own flag at <c>Build()</c> time, so an outbox interceptor never satisfies inbox
    ///     enforcement in a shared configuration scope, and a same-named user method never satisfies it either.
    /// </remarks>
    internal static bool HasSaveChangesInterceptorInScope(
        InvocationExpressionSyntax enforceTransactionalInvocation,
        SemanticModel semanticModel,
        LiteBusKnownSymbols symbols)
    {
        var axis = GetEnforcementAxis(enforceTransactionalInvocation, semanticModel, symbols);
        var scope = GetConfigurationScope(enforceTransactionalInvocation);

        foreach (var invocation in scope.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (ReferenceEquals(invocation, enforceTransactionalInvocation))
            {
                continue;
            }

            if (GetInvokedMethodName(invocation) != "EnableSaveChangesInterceptor")
            {
                continue;
            }

            var method = semanticModel.GetSymbolInfo(invocation).Symbol as IMethodSymbol;

            if (method is not null &&
                method.Name == "EnableSaveChangesInterceptor" &&
                IsSameAxisInterceptor(method, symbols, axis))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether the enclosing scope enables the save-changes interceptor for transactional EF storage.
    /// </summary>
    /// <param name="enforceTransactionalInvocation">The transactional enforcement invocation.</param>
    /// <param name="semanticModel">The semantic model.</param>
    /// <returns><see langword="true" /> when the interceptor is enabled in the same scope.</returns>
    internal static bool HasSaveChangesInterceptorInScope(
        InvocationExpressionSyntax enforceTransactionalInvocation,
        SemanticModel semanticModel)
    {
        return HasSaveChangesInterceptorInScope(
            enforceTransactionalInvocation,
            semanticModel,
            LiteBusCompilationCache.Get(semanticModel.Compilation).Symbols);
    }

    /// <summary>
    ///     Determines whether the invocation enables an inbox or outbox processor.
    /// </summary>
    /// <param name="invocation">The invocation expression syntax.</param>
    /// <param name="semanticModel">The semantic model.</param>
    /// <param name="isInbox">When <see langword="true" />, checks inbox processor enablement; otherwise, outbox.</param>
    /// <param name="symbols">The well-known symbols resolved once for the compilation.</param>
    /// <returns><see langword="true" /> when the invocation enables a processor.</returns>
    internal static bool IsProcessorEnablement(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        bool isInbox,
        LiteBusKnownSymbols symbols)
    {
        var method = semanticModel.GetSymbolInfo(invocation).Symbol as IMethodSymbol;

        if (method is null)
        {
            return false;
        }

        var expectedName = isInbox ? "EnableInboxProcessor" : "EnableOutboxProcessor";

        if (method.Name != expectedName)
        {
            return false;
        }

        var expectedBuilder = isInbox ? symbols.InboxModuleBuilder : symbols.OutboxModuleBuilder;
        var typeName = isInbox ? "InboxModuleBuilder" : "OutboxModuleBuilder";
        var namespaceName = isInbox ? "LiteBus.Inbox.Abstractions" : "LiteBus.Outbox.Abstractions";

        return IsExpectedBuilderType(method.ContainingType, expectedBuilder, typeName, namespaceName);
    }

    /// <summary>
    ///     Determines whether the invocation enables an inbox or outbox processor.
    /// </summary>
    /// <param name="invocation">The invocation expression syntax.</param>
    /// <param name="semanticModel">The semantic model.</param>
    /// <param name="isInbox">When <see langword="true" />, checks inbox processor enablement; otherwise, outbox.</param>
    /// <returns><see langword="true" /> when the invocation enables a processor.</returns>
    internal static bool IsProcessorEnablement(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        bool isInbox)
    {
        return IsProcessorEnablement(
            invocation,
            semanticModel,
            isInbox,
            LiteBusCompilationCache.Get(semanticModel.Compilation).Symbols);
    }

    /// <summary>
    ///     Determines whether the invocation enforces transactional EF storage setup.
    /// </summary>
    /// <param name="invocation">The invocation expression syntax.</param>
    /// <param name="semanticModel">The semantic model.</param>
    /// <param name="symbols">The well-known symbols resolved once for the compilation.</param>
    /// <returns><see langword="true" /> when the invocation enforces transactional setup.</returns>
    internal static bool IsTransactionalStorageEnforcement(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        LiteBusKnownSymbols symbols)
    {
        var method = semanticModel.GetSymbolInfo(invocation).Symbol as IMethodSymbol;

        if (method?.Name != "EnforceTransactionalSetup")
        {
            return false;
        }

        return IsExpectedBuilderType(
                   method.ContainingType,
                   symbols.EfCoreInboxStorageModuleBuilder,
                   "EfCoreInboxStorageModuleBuilder",
                   "LiteBus.Inbox.Storage.EntityFrameworkCore") ||
               IsExpectedBuilderType(
                   method.ContainingType,
                   symbols.EfCoreOutboxStorageModuleBuilder,
                   "EfCoreOutboxStorageModuleBuilder",
                   "LiteBus.Outbox.Storage.EntityFrameworkCore");
    }

    /// <summary>
    ///     Determines whether the invocation enforces transactional EF storage setup.
    /// </summary>
    /// <param name="invocation">The invocation expression syntax.</param>
    /// <param name="semanticModel">The semantic model.</param>
    /// <returns><see langword="true" /> when the invocation enforces transactional setup.</returns>
    internal static bool IsTransactionalStorageEnforcement(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel)
    {
        return IsTransactionalStorageEnforcement(
            invocation,
            semanticModel,
            LiteBusCompilationCache.Get(semanticModel.Compilation).Symbols);
    }

    /// <summary>
    ///     Determines whether a type is the Entity Framework Core inbox storage module builder.
    /// </summary>
    /// <param name="type">The candidate type symbol.</param>
    /// <param name="symbols">The well-known symbols resolved once for the compilation.</param>
    /// <returns><see langword="true" /> when the type is the inbox storage builder; otherwise, <see langword="false" />.</returns>
    internal static bool IsEfCoreInboxStorageBuilder(ITypeSymbol? type, LiteBusKnownSymbols symbols)
    {
        return IsExpectedBuilderType(
            type,
            symbols.EfCoreInboxStorageModuleBuilder,
            "EfCoreInboxStorageModuleBuilder",
            "LiteBus.Inbox.Storage.EntityFrameworkCore");
    }

    /// <summary>
    ///     Gets the invoked method name as written in syntax, without binding semantics.
    /// </summary>
    /// <param name="invocation">The invocation expression syntax.</param>
    /// <returns>The method name as written, or <see langword="null" /> when the invocation has no method name.</returns>
    /// <remarks>
    ///     Member access, conditional member binding, and bare method names are read directly, so a generic name such
    ///     as <c>Register&lt;T&gt;</c> reports <c>Register</c>. Callers use this name to skip semantic binding for
    ///     invocations that cannot match the method they are looking for.
    /// </remarks>
    internal static string? GetInvokedMethodName(InvocationExpressionSyntax invocation)
    {
        var expression = invocation.Expression;

        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess.Name.Identifier.ValueText,
            MemberBindingExpressionSyntax memberBinding => memberBinding.Name.Identifier.ValueText,
            SimpleNameSyntax simpleName => simpleName.Identifier.ValueText,
            _ => null,
        };
    }

    /// <summary>
    ///     Gets the configuration scope that contains a module builder callback.
    /// </summary>
    /// <param name="invocation">The configuration invocation.</param>
    /// <returns>The enclosing syntax node that bounds the configuration scope.</returns>
    private static SyntaxNode GetConfigurationScope(InvocationExpressionSyntax invocation)
    {
        for (var node = invocation.Parent; node is not null; node = node.Parent)
        {
            if (node is AnonymousFunctionExpressionSyntax or MethodDeclarationSyntax or ConstructorDeclarationSyntax)
            {
                return node;
            }
        }

        return invocation.SyntaxTree.GetRoot();
    }

    /// <summary>
    ///     Gets the storage axis enforced by a transactional setup invocation.
    /// </summary>
    /// <param name="invocation">The transactional enforcement invocation.</param>
    /// <param name="semanticModel">The semantic model.</param>
    /// <param name="symbols">The well-known symbols resolved once for the compilation.</param>
    /// <returns>
    ///     <see langword="true" /> for the inbox axis, <see langword="false" /> for the outbox axis, or
    ///     <see langword="null" /> when the receiver type is unknown.
    /// </returns>
    private static bool? GetEnforcementAxis(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        LiteBusKnownSymbols symbols)
    {
        var method = semanticModel.GetSymbolInfo(invocation).Symbol as IMethodSymbol;

        if (IsEfCoreInboxStorageBuilder(method?.ContainingType, symbols))
        {
            return true;
        }

        if (IsExpectedBuilderType(
                method?.ContainingType,
                symbols.EfCoreOutboxStorageModuleBuilder,
                "EfCoreOutboxStorageModuleBuilder",
                "LiteBus.Outbox.Storage.EntityFrameworkCore"))
        {
            return false;
        }

        return null;
    }

    /// <summary>
    ///     Determines whether the interceptor method runs on the same storage axis as the enforcement call.
    /// </summary>
    /// <param name="method">The interceptor candidate method symbol.</param>
    /// <param name="symbols">The well-known symbols resolved once for the compilation.</param>
    /// <param name="axis">
    ///     The enforced axis: <see langword="true" /> for inbox, <see langword="false" /> for outbox, or
    ///     <see langword="null" /> when the receiver type is unknown.
    /// </param>
    /// <returns><see langword="true" /> when the interceptor satisfies the enforcement; otherwise, <see langword="false" />.</returns>
    private static bool IsSameAxisInterceptor(IMethodSymbol method, LiteBusKnownSymbols symbols, bool? axis)
    {
        if (axis is null)
        {
            return true;
        }

        return axis.Value
            ? IsEfCoreInboxStorageBuilder(method.ContainingType, symbols)
            : IsExpectedBuilderType(
                method.ContainingType,
                symbols.EfCoreOutboxStorageModuleBuilder,
                "EfCoreOutboxStorageModuleBuilder",
                "LiteBus.Outbox.Storage.EntityFrameworkCore");
    }

    /// <summary>
    ///     Determines whether the method registers a dispatcher for the supplied processor axis.
    /// </summary>
    /// <param name="method">The invoked method symbol.</param>
    /// <param name="symbols">The well-known symbols resolved once for the compilation.</param>
    /// <param name="isInbox">When <see langword="true" />, checks inbox dispatcher registration; otherwise, outbox.</param>
    /// <returns><see langword="true" /> when the method registers a dispatcher for the axis.</returns>
    private static bool IsDispatcherRegistration(IMethodSymbol method, LiteBusKnownSymbols symbols, bool isInbox)
    {
        if (method.Name is not (
            "UseInProcessDispatch"
            or "UseAmqpDispatch"
            or "UseInMemoryDispatch"
            or "UseAzureServiceBusDispatch"
            or "UseAwsSqsDispatch"
            or "UseKafkaDispatch"
            or "RegisterDispatcher"))
        {
            return false;
        }

        var expectedBuilder = isInbox ? symbols.InboxModuleBuilder : symbols.OutboxModuleBuilder;
        var typeName = isInbox ? "InboxModuleBuilder" : "OutboxModuleBuilder";
        var namespaceName = isInbox ? "LiteBus.Inbox.Abstractions" : "LiteBus.Outbox.Abstractions";

        if (IsExpectedBuilderType(method.ContainingType, expectedBuilder, typeName, namespaceName))
        {
            return true;
        }

        // ReducedFrom carries the original signature including the "this" parameter. It has to be preferred over the
        // reduced symbol, whose Parameters[0] is the first ordinary parameter and therefore matches the builder only
        // for extensions that take nothing else. An optional configuration argument is enough to break that.
        var declaredMethod = method.ReducedFrom ?? method;

        if (declaredMethod is { IsExtensionMethod: true, Parameters.Length: > 0 })
        {
            return IsExpectedBuilderType(declaredMethod.Parameters[0].Type, expectedBuilder, typeName, namespaceName);
        }

        return false;
    }

    /// <summary>
    ///     Determines whether a type is the expected module builder type.
    /// </summary>
    /// <param name="type">The candidate type symbol.</param>
    /// <param name="expectedBuilder">The cached builder symbol, when the compilation references it.</param>
    /// <param name="typeName">The expected builder type name.</param>
    /// <param name="namespaceName">The expected builder namespace.</param>
    /// <returns><see langword="true" /> when the type is the expected builder.</returns>
    /// <remarks>
    ///     Symbol equality decides first. The name and namespace check that follows covers a builder declared in the
    ///     analyzed source beside a referenced builder of the same full name, and a compilation whose metadata
    ///     lookup cannot resolve the builder, without formatting the candidate type.
    /// </remarks>
    private static bool IsExpectedBuilderType(
        ITypeSymbol? type,
        INamedTypeSymbol? expectedBuilder,
        string typeName,
        string namespaceName)
    {
        if (type is null)
        {
            return false;
        }

        if (expectedBuilder is not null &&
            SymbolEqualityComparer.Default.Equals(type, expectedBuilder))
        {
            return true;
        }

        return type is INamedTypeSymbol namedType &&
               namedType.ContainingType is null &&
               namedType.Arity == 0 &&
               namedType.Name == typeName &&
               NamespaceMatches(namedType.ContainingNamespace, namespaceName);
    }

    /// <summary>
    ///     Determines whether a namespace symbol names the expected dotted namespace without formatting it.
    /// </summary>
    /// <param name="namespaceSymbol">The candidate namespace symbol.</param>
    /// <param name="expectedNamespace">The expected dotted namespace name.</param>
    /// <returns><see langword="true" /> when the namespace matches the expected name segment by segment.</returns>
    private static bool NamespaceMatches(INamespaceSymbol? namespaceSymbol, string expectedNamespace)
    {
        if (namespaceSymbol is null || namespaceSymbol.IsGlobalNamespace)
        {
            return expectedNamespace.Length == 0;
        }

        var expectedEnd = expectedNamespace.Length;

        for (var current = namespaceSymbol; current is not null && !current.IsGlobalNamespace; current = current.ContainingNamespace)
        {
            if (expectedEnd == 0)
            {
                return false;
            }

            var segmentStart = expectedNamespace.LastIndexOf('.', expectedEnd - 1) + 1;
            var segmentLength = expectedEnd - segmentStart;

            if (current.Name.Length != segmentLength ||
                string.Compare(expectedNamespace, segmentStart, current.Name, 0, segmentLength, StringComparison.Ordinal) != 0)
            {
                return false;
            }

            expectedEnd = segmentStart == 0 ? 0 : segmentStart - 1;
        }

        return expectedEnd == 0;
    }
}
