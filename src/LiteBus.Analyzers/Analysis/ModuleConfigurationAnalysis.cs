using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Semantic helpers for inbox and outbox module builder configuration.
/// </summary>
internal static class ModuleConfigurationAnalysis
{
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
        var scope = GetConfigurationScope(enableProcessorInvocation);
        var isInbox = IsProcessorEnablement(enableProcessorInvocation, semanticModel, true);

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

            if (isInbox && IsInboxDispatcherRegistration(method, compilation))
            {
                return true;
            }

            if (!isInbox && IsOutboxDispatcherRegistration(method, compilation))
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
    /// <remarks>
    ///     The interceptor counts only on the same storage axis (inbox or outbox) as the enforcement call. Each
    ///     builder enforces its own flag at <c>Build()</c> time, so an outbox interceptor never satisfies inbox
    ///     enforcement in a shared configuration scope, and a same-named user method never satisfies it either.
    /// </remarks>
    internal static bool HasSaveChangesInterceptorInScope(
        InvocationExpressionSyntax enforceTransactionalInvocation,
        SemanticModel semanticModel)
    {
        var axis = GetEnforcementAxis(enforceTransactionalInvocation, semanticModel);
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
                IsSameAxisInterceptor(method, axis))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Gets the storage axis enforced by a transactional setup invocation.
    /// </summary>
    /// <param name="invocation">The transactional enforcement invocation.</param>
    /// <param name="semanticModel">The semantic model.</param>
    /// <returns>The enforced axis, or <see langword="null" /> when the receiver type is unknown.</returns>
    private static string? GetEnforcementAxis(InvocationExpressionSyntax invocation, SemanticModel semanticModel)
    {
        var method = semanticModel.GetSymbolInfo(invocation).Symbol as IMethodSymbol;
        var containingType = method?.ContainingType?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        return containingType switch
        {
            "global::LiteBus.Inbox.Storage.EntityFrameworkCore.EfCoreInboxStorageModuleBuilder" or
            "LiteBus.Inbox.Storage.EntityFrameworkCore.EfCoreInboxStorageModuleBuilder" => "inbox",
            "global::LiteBus.Outbox.Storage.EntityFrameworkCore.EfCoreOutboxStorageModuleBuilder" or
            "LiteBus.Outbox.Storage.EntityFrameworkCore.EfCoreOutboxStorageModuleBuilder" => "outbox",
            _ => null,
        };
    }

    /// <summary>
    ///     Determines whether the interceptor method runs on the same storage axis as the enforcement call.
    /// </summary>
    /// <param name="method">The interceptor candidate method symbol.</param>
    /// <param name="axis">The enforced axis, or <see langword="null" /> when the receiver type is unknown.</param>
    /// <returns><see langword="true" /> when the interceptor satisfies the enforcement; otherwise, <see langword="false" />.</returns>
    private static bool IsSameAxisInterceptor(IMethodSymbol method, string? axis)
    {
        if (axis is null)
        {
            return true;
        }

        var containingType = method.ContainingType?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        return axis switch
        {
            "inbox" => containingType is
                "global::LiteBus.Inbox.Storage.EntityFrameworkCore.EfCoreInboxStorageModuleBuilder" or
                "LiteBus.Inbox.Storage.EntityFrameworkCore.EfCoreInboxStorageModuleBuilder",
            "outbox" => containingType is
                "global::LiteBus.Outbox.Storage.EntityFrameworkCore.EfCoreOutboxStorageModuleBuilder" or
                "LiteBus.Outbox.Storage.EntityFrameworkCore.EfCoreOutboxStorageModuleBuilder",
            _ => true,
        };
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
        var method = semanticModel.GetSymbolInfo(invocation).Symbol as IMethodSymbol;

        if (method is null)
        {
            return false;
        }

        var expectedName = isInbox ? "EnableInboxProcessor" : "EnableOutboxProcessor";

        var expectedBuilder = isInbox
            ? "LiteBus.Inbox.Abstractions.InboxModuleBuilder"
            : "LiteBus.Outbox.Abstractions.OutboxModuleBuilder";

        if (method.Name != expectedName)
        {
            return false;
        }

        var containingType = method.ContainingType?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        return containingType == expectedBuilder ||
               containingType == $"global::{expectedBuilder}";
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
        var method = semanticModel.GetSymbolInfo(invocation).Symbol as IMethodSymbol;

        if (method?.Name != "EnforceTransactionalSetup")
        {
            return false;
        }

        var containingType = method.ContainingType?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        return containingType is
            "global::LiteBus.Inbox.Storage.EntityFrameworkCore.EfCoreInboxStorageModuleBuilder" or
            "LiteBus.Inbox.Storage.EntityFrameworkCore.EfCoreInboxStorageModuleBuilder" or
            "global::LiteBus.Outbox.Storage.EntityFrameworkCore.EfCoreOutboxStorageModuleBuilder" or
            "LiteBus.Outbox.Storage.EntityFrameworkCore.EfCoreOutboxStorageModuleBuilder";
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
    ///     Determines whether the method registers an inbox dispatcher.
    /// </summary>
    /// <param name="method">The invoked method symbol.</param>
    /// <param name="compilation">The compilation being analyzed.</param>
    /// <returns><see langword="true" /> when the method registers an inbox dispatcher.</returns>
    private static bool IsInboxDispatcherRegistration(IMethodSymbol method, Compilation compilation)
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

        var inboxBuilder = compilation.GetTypeByMetadataName("LiteBus.Inbox.Abstractions.InboxModuleBuilder");

        if (inboxBuilder is not null && SymbolEqualityComparer.Default.Equals(method.ContainingType, inboxBuilder))
        {
            return true;
        }

        // ReducedFrom carries the original signature including the "this" parameter. It has to be preferred over the
        // reduced symbol, whose Parameters[0] is the first ordinary parameter and therefore matches the builder only
        // for extensions that take nothing else. An optional configuration argument is enough to break that.
        var declaredMethod = method.ReducedFrom ?? method;

        if (declaredMethod is { IsExtensionMethod: true, Parameters.Length: > 0 })
        {
            var firstParameterType = declaredMethod.Parameters[0].Type;

            if (inboxBuilder is not null &&
                SymbolEqualityComparer.Default.Equals(firstParameterType, inboxBuilder))
            {
                return true;
            }

            return IsNamedModuleBuilder(firstParameterType, "InboxModuleBuilder", "LiteBus.Inbox.Abstractions");
        }

        return false;
    }

    /// <summary>
    ///     Determines whether the method registers an outbox dispatcher.
    /// </summary>
    /// <param name="method">The invoked method symbol.</param>
    /// <param name="compilation">The compilation being analyzed.</param>
    /// <returns><see langword="true" /> when the method registers an outbox dispatcher.</returns>
    private static bool IsOutboxDispatcherRegistration(IMethodSymbol method, Compilation compilation)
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

        var outboxBuilder = compilation.GetTypeByMetadataName("LiteBus.Outbox.Abstractions.OutboxModuleBuilder");

        if (outboxBuilder is not null && SymbolEqualityComparer.Default.Equals(method.ContainingType, outboxBuilder))
        {
            return true;
        }

        // ReducedFrom carries the original signature including the "this" parameter. It has to be preferred over the
        // reduced symbol, whose Parameters[0] is the first ordinary parameter and therefore matches the builder only
        // for extensions that take nothing else. An optional configuration argument is enough to break that.
        var declaredMethod = method.ReducedFrom ?? method;

        if (declaredMethod is { IsExtensionMethod: true, Parameters.Length: > 0 })
        {
            var firstParameterType = declaredMethod.Parameters[0].Type;

            if (outboxBuilder is not null &&
                SymbolEqualityComparer.Default.Equals(firstParameterType, outboxBuilder))
            {
                return true;
            }

            return IsNamedModuleBuilder(firstParameterType, "OutboxModuleBuilder", "LiteBus.Outbox.Abstractions");
        }

        return false;
    }

    /// <summary>
    ///     Matches module builder extension targets when metadata lookup is unavailable in the analyzed compilation.
    /// </summary>
    /// <param name="type">The extension method first parameter type.</param>
    /// <param name="typeName">The expected builder type name.</param>
    /// <param name="namespaceName">The expected builder namespace.</param>
    /// <returns><see langword="true" /> when the type matches the expected builder.</returns>
    private static bool IsNamedModuleBuilder(ITypeSymbol type, string typeName, string namespaceName)
    {
        return type.Name == typeName &&
               type.ContainingNamespace?.ToDisplayString() == namespaceName;
    }
}
