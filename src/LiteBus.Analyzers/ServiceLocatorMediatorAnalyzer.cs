using System;
using System.Collections.Immutable;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports code inside handlers and application services that resolves LiteBus mediators from
///     <c>IServiceProvider</c> instead of constructor injection.
/// </summary>
/// <remarks>
///     <para>
///         Calling <c>IServiceProvider.GetService</c> or <c>GetRequiredService</c> for
///         <c>ICommandMediator</c>, <c>IQueryMediator</c>, <c>IEventMediator</c>, or <c>IMessageMediator</c> inside
///         a handler, pre-handler, post-handler, completion handler, or application service hides the mediator
///         dependency from constructor inspection and bypasses analyzer rules such as LB1003 and LB1023.
///     </para>
///     <para>
///         Composition roots, platform and infrastructure helpers, hosting infrastructure, DI registration
///         extensions, and test helpers are excluded so legitimate host wiring and test fixtures stay silent.
///     </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ServiceLocatorMediatorAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    ///     Assembly names identifying unit or integration test frameworks.
    /// </summary>
    private static readonly string[] TestFrameworkAssemblyNames =
    [
        "xunit.core",
        "xunit.v3.core",
        "xunit.assert",
        "nunit.framework",
        "Microsoft.VisualStudio.TestPlatform.TestFramework",
        "Microsoft.VisualStudio.TestTools.UnitTesting",
        "TUnit.Core"
    ];

    /// <summary>
    ///     Additional messaging-level main handler metadata names not present in <see cref="HandlerAnalysis.HandlerInterfaceMap" />.
    /// </summary>
    private static readonly string[] MessagingMainHandlerMetadataNames =
    [
        "LiteBus.Messaging.Abstractions.IAsyncMessageHandler`1",
        "LiteBus.Messaging.Abstractions.IAsyncMessageHandler`2",
        "LiteBus.Messaging.Abstractions.IMessageHandler`2",
        "LiteBus.Messaging.Abstractions.IStreamMessageHandler`2"
    ];

    /// <summary>
    ///     Assembly name suffixes identifying platform, infrastructure, hosting, web host, or test assemblies
    ///     excluded from reporting for non-pipeline types.
    /// </summary>
    private static readonly string[] InfrastructureAssemblyNames =
    [
        "Platform",
        "Infrastructure",
        "Hosting",
        "WebApi",
        "Testing"
    ];

    /// <summary>
    ///     Hosting and runtime infrastructure contract metadata names excluded from reporting.
    /// </summary>
    private static readonly string[] HostingInterfaceMetadataNames =
    [
        "Microsoft.Extensions.Hosting.IHostedService",
        "Microsoft.AspNetCore.Hosting.IStartupFilter",
        "LiteBus.Runtime.Abstractions.IModule",
        "LiteBus.Runtime.Abstractions.IApplicationModule",
        "LiteBus.Runtime.Abstractions.ICompositeModule",
        "LiteBus.Runtime.Abstractions.IBackgroundService",
        "LiteBus.Runtime.Abstractions.IStartupTask",
        "LiteBus.Runtime.Abstractions.IDiagnosticCheck"
    ];

    /// <summary>
    ///     DI and composition builder metadata names whose presence on a method marks composition wiring.
    /// </summary>
    private static readonly string[] CompositionTypeMetadataNames =
    [
        "Microsoft.Extensions.DependencyInjection.IServiceCollection",
        "Microsoft.Extensions.Hosting.IHostBuilder",
        "Microsoft.Extensions.Hosting.IHostApplicationBuilder",
        "Microsoft.Extensions.Hosting.IHost",
        "Microsoft.AspNetCore.Builder.IApplicationBuilder",
        "Microsoft.AspNetCore.Builder.WebApplicationBuilder",
        "Microsoft.AspNetCore.Builder.WebApplication",
        "Microsoft.AspNetCore.Routing.IEndpointRouteBuilder",
        "LiteBus.Runtime.Abstractions.ILiteBusBuilder",
        "LiteBus.Runtime.Abstractions.IModuleConfiguration",
        "LiteBus.Runtime.Abstractions.IModuleRegistry"
    ];

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.ServiceLocatorMediatorResolution];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(RegisterServiceLocatorAnalysis);
    }

    /// <summary>
    ///     Registers invocation analysis when the compilation references <c>IServiceProvider</c> and at least one
    ///     LiteBus mediator contract outside test assemblies.
    /// </summary>
    /// <param name="context">The compilation start analysis context.</param>
    private static void RegisterServiceLocatorAnalysis(CompilationStartAnalysisContext context)
    {
        var cache = LiteBusCompilationCache.Get(context.Compilation);
        var symbols = cache.Symbols;

        if (symbols.SystemIServiceProvider is null)
        {
            return;
        }

        if (symbols.ICommandMediator is null &&
            symbols.IQueryMediator is null &&
            symbols.IEventMediator is null &&
            symbols.IMessageMediator is null)
        {
            return;
        }

        if (IsTestFrameworkCompilation(context.Compilation))
        {
            return;
        }

        var messagingMainHandlers = ResolveTypes(cache, MessagingMainHandlerMetadataNames);
        var hostingInterfaces = ResolveTypes(cache, HostingInterfaceMetadataNames);
        var compositionTypes = ResolveTypes(cache, CompositionTypeMetadataNames);

        context.RegisterOperationAction(
            operationContext => AnalyzeInvocation(
                operationContext,
                symbols,
                messagingMainHandlers,
                hostingInterfaces,
                compositionTypes),
            OperationKind.Invocation);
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
    ///     Determines whether the analyzed compilation references a known unit-testing framework.
    /// </summary>
    /// <param name="compilation">The compilation under analysis.</param>
    /// <returns><see langword="true" /> when a test framework assembly is referenced; otherwise, <see langword="false" />.</returns>
    private static bool IsTestFrameworkCompilation(Compilation compilation)
    {
        foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            foreach (var testAssembly in TestFrameworkAssemblyNames)
            {
                if (string.Equals(assembly.Name, testAssembly, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    ///     Inspects one invocation operation for service-locator resolution of a LiteBus mediator.
    /// </summary>
    /// <param name="context">The operation analysis context.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <param name="messagingMainHandlers">The resolved messaging-level main handler interfaces.</param>
    /// <param name="hostingInterfaces">The resolved hosting and runtime infrastructure interfaces.</param>
    /// <param name="compositionTypes">The resolved DI and composition builder types.</param>
    private static void AnalyzeInvocation(
        OperationAnalysisContext context,
        LiteBusKnownSymbols symbols,
        ImmutableArray<INamedTypeSymbol> messagingMainHandlers,
        ImmutableArray<INamedTypeSymbol> hostingInterfaces,
        ImmutableArray<INamedTypeSymbol> compositionTypes)
    {
        if (context.Operation is not IInvocationOperation invocation ||
            invocation.Syntax is not InvocationExpressionSyntax syntax ||
            !IsServiceResolutionSyntaxName(syntax))
        {
            return;
        }

        var method = invocation.TargetMethod;

        if (method.Name is not ("GetService" or "GetRequiredService"))
        {
            return;
        }

        if (!IsServiceProviderReceiver(method, symbols.SystemIServiceProvider!))
        {
            return;
        }

        var resolvedServiceType = TryGetResolvedServiceType(invocation, method, symbols.SystemType);

        if (resolvedServiceType is null || !IsMediatorInterface(resolvedServiceType, symbols))
        {
            return;
        }

        var enclosingSymbol = UnwrapEnclosingSymbol(context.ContainingSymbol);
        var containingType = enclosingSymbol.ContainingType;

        if (containingType is null)
        {
            return;
        }

        if (IsTestHelperOrTestMethod(enclosingSymbol, containingType))
        {
            return;
        }

        if (!IsLiteBusPipelineType(containingType, symbols, messagingMainHandlers) &&
            IsCompositionOrHostingContext(invocation, enclosingSymbol, containingType, hostingInterfaces, compositionTypes))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.ServiceLocatorMediatorResolution,
            syntax.GetLocation(),
            containingType.Name,
            resolvedServiceType.Name,
            method.Name));
    }

    /// <summary>
    ///     Performs a syntactic pre-check for <c>GetService</c> or <c>GetRequiredService</c> without binding.
    /// </summary>
    /// <param name="invocation">The invocation syntax node.</param>
    /// <returns><see langword="true" /> when the invoked name matches; otherwise, <see langword="false" />.</returns>
    private static bool IsServiceResolutionSyntaxName(InvocationExpressionSyntax invocation)
    {
        var name = invocation.Expression switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess.Name.Identifier.Text,
            MemberBindingExpressionSyntax memberBinding => memberBinding.Name.Identifier.Text,
            SimpleNameSyntax simpleName => simpleName.Identifier.Text,
            _ => null
        };

        return name is "GetService" or "GetRequiredService";
    }

    /// <summary>
    ///     Determines whether the invoked method operates on <c>System.IServiceProvider</c>.
    /// </summary>
    /// <param name="method">The invoked method symbol.</param>
    /// <param name="serviceProviderInterface">The <c>System.IServiceProvider</c> symbol.</param>
    /// <returns><see langword="true" /> when the receiver or first parameter is an <c>IServiceProvider</c>; otherwise, <see langword="false" />.</returns>
    private static bool IsServiceProviderReceiver(IMethodSymbol method, INamedTypeSymbol serviceProviderInterface)
    {
        ITypeSymbol? receiverType;

        if (method.ReducedFrom is IMethodSymbol original)
        {
            receiverType = original.Parameters.Length > 0 ? original.Parameters[0].Type : null;
        }
        else if (method.IsExtensionMethod)
        {
            receiverType = method.Parameters.Length > 0 ? method.Parameters[0].Type : null;
        }
        else
        {
            receiverType = method.ContainingType;
        }

        if (receiverType is null)
        {
            return false;
        }

        if (SymbolEqualityComparer.Default.Equals(receiverType.OriginalDefinition, serviceProviderInterface))
        {
            return true;
        }

        foreach (var implemented in receiverType.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(implemented.OriginalDefinition, serviceProviderInterface))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Extracts the target service type from a generic or <c>typeof(...)</c> service-provider resolution call.
    /// </summary>
    /// <param name="invocation">The invocation operation.</param>
    /// <param name="method">The invoked method symbol.</param>
    /// <param name="systemTypeSymbol">The <c>System.Type</c> symbol, when resolved.</param>
    /// <returns>The resolved service type symbol, or <see langword="null" /> when it cannot be determined statically.</returns>
    private static ITypeSymbol? TryGetResolvedServiceType(
        IInvocationOperation invocation,
        IMethodSymbol method,
        INamedTypeSymbol? systemTypeSymbol)
    {
        if (method.IsGenericMethod && method.TypeArguments.Length == 1)
        {
            return method.TypeArguments[0];
        }

        if (systemTypeSymbol is null)
        {
            return null;
        }

        foreach (var argument in invocation.Arguments)
        {
            if (argument.Parameter is null ||
                !SymbolEqualityComparer.Default.Equals(argument.Parameter.Type, systemTypeSymbol))
            {
                continue;
            }

            var value = UnwrapConversion(argument.Value);

            if (value is ITypeOfOperation typeOfOperation)
            {
                return typeOfOperation.TypeOperand;
            }
        }

        return null;
    }

    /// <summary>
    ///     Strips implicit or explicit compiler conversions from an operation.
    /// </summary>
    /// <param name="operation">The operation to unwrap.</param>
    /// <returns>The underlying operation.</returns>
    private static IOperation UnwrapConversion(IOperation operation)
    {
        var current = operation;

        while (current is IConversionOperation conversion)
        {
            current = conversion.Operand;
        }

        return current;
    }

    /// <summary>
    ///     Determines whether the resolved service type is one of the four LiteBus mediator interfaces.
    /// </summary>
    /// <param name="serviceType">The service type being resolved.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <returns><see langword="true" /> when the service type is a LiteBus mediator interface; otherwise, <see langword="false" />.</returns>
    private static bool IsMediatorInterface(ITypeSymbol serviceType, LiteBusKnownSymbols symbols)
    {
        return (symbols.ICommandMediator is not null && SymbolEqualityComparer.Default.Equals(serviceType, symbols.ICommandMediator)) ||
               (symbols.IQueryMediator is not null && SymbolEqualityComparer.Default.Equals(serviceType, symbols.IQueryMediator)) ||
               (symbols.IEventMediator is not null && SymbolEqualityComparer.Default.Equals(serviceType, symbols.IEventMediator)) ||
               (symbols.IMessageMediator is not null && SymbolEqualityComparer.Default.Equals(serviceType, symbols.IMessageMediator));
    }

    /// <summary>
    ///     Walks out of lambdas and local functions to the enclosing member symbol.
    /// </summary>
    /// <param name="symbol">The immediate containing symbol.</param>
    /// <returns>The enclosing method, field, or property symbol.</returns>
    private static ISymbol UnwrapEnclosingSymbol(ISymbol symbol)
    {
        var current = symbol;

        while (current is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction })
        {
            current = current.ContainingSymbol;
        }

        return current;
    }

    /// <summary>
    ///     Determines whether the enclosing type implements any LiteBus handler or pipeline stage contract.
    /// </summary>
    /// <param name="type">The enclosing type symbol.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <param name="messagingMainHandlers">The resolved messaging-level main handler interfaces.</param>
    /// <returns><see langword="true" /> when the type is a LiteBus handler or pipeline component; otherwise, <see langword="false" />.</returns>
    private static bool IsLiteBusPipelineType(
        INamedTypeSymbol type,
        LiteBusKnownSymbols symbols,
        ImmutableArray<INamedTypeSymbol> messagingMainHandlers)
    {
        if (HandlerAnalysis.IsHandlerType(type, symbols))
        {
            return true;
        }

        foreach (var candidate in type.AllInterfaces)
        {
            if (!candidate.IsGenericType)
            {
                continue;
            }

            var original = candidate.OriginalDefinition;

            foreach (var mainHandler in messagingMainHandlers)
            {
                if (SymbolEqualityComparer.Default.Equals(original, mainHandler))
                {
                    return true;
                }
            }

            if (MatchesSymbol(original, symbols.IMessagePreHandler) ||
                MatchesSymbol(original, symbols.IMessagePostHandler) ||
                MatchesSymbol(original, symbols.IMessagePostHandlerWithResult) ||
                MatchesSymbol(original, symbols.IMessageErrorHandler) ||
                MatchesSymbol(original, symbols.IMessageErrorHandlerWithResult) ||
                MatchesSymbol(original, symbols.IMessageCompletionHandler) ||
                MatchesSymbol(original, symbols.IMessageCompletionHandlerWithResult) ||
                MatchesSymbol(original, symbols.IMessageGuard) ||
                MatchesSymbol(original, symbols.IMessageValidator) ||
                MatchesSymbol(original, symbols.IMessageShortcutUntyped) ||
                MatchesSymbol(original, symbols.IMessageShortcutTyped) ||
                MatchesSymbol(original, symbols.IMessageRefusalMapper) ||
                MatchesSymbol(original, symbols.IMessageParser) ||
                MatchesSymbol(original, symbols.IMessageContextLoader))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether the enclosing member or type is a test or test helper.
    /// </summary>
    /// <param name="enclosingSymbol">The enclosing member symbol.</param>
    /// <param name="containingType">The containing type symbol.</param>
    /// <returns><see langword="true" /> when the code belongs to a test or test helper; otherwise, <see langword="false" />.</returns>
    private static bool IsTestHelperOrTestMethod(ISymbol enclosingSymbol, INamedTypeSymbol containingType)
    {
        if (HasTestAttribute(enclosingSymbol) || HasTestAttribute(containingType))
        {
            return true;
        }

        var typeName = containingType.Name;

        if (typeName.EndsWith("TestHelper", StringComparison.Ordinal) ||
            typeName.EndsWith("TestHelpers", StringComparison.Ordinal) ||
            typeName.EndsWith("TestFixture", StringComparison.Ordinal) ||
            typeName.EndsWith("TestBase", StringComparison.Ordinal) ||
            typeName.EndsWith("Tests", StringComparison.Ordinal))
        {
            return true;
        }

        for (var ns = containingType.ContainingNamespace; ns is { IsGlobalNamespace: false }; ns = ns.ContainingNamespace)
        {
            if (ns.Name is "Tests" or "UnitTests" or "IntegrationTests" or "TestHelpers" or "Testing")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether a symbol carries a unit-test attribute.
    /// </summary>
    /// <param name="symbol">The symbol to inspect.</param>
    /// <returns><see langword="true" /> when a test attribute is present; otherwise, <see langword="false" />.</returns>
    private static bool HasTestAttribute(ISymbol symbol)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            var name = attribute.AttributeClass?.Name;

            if (name is "FactAttribute"
                or "TheoryAttribute"
                or "TestAttribute"
                or "TestMethodAttribute"
                or "TestCaseAttribute"
                or "TestClassAttribute"
                or "TestFixtureAttribute")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether the invocation runs inside composition, hosting, or DI registration code.
    /// </summary>
    /// <param name="invocation">The invocation operation.</param>
    /// <param name="enclosingSymbol">The enclosing member symbol.</param>
    /// <param name="containingType">The containing type symbol.</param>
    /// <param name="hostingInterfaces">The resolved hosting and runtime infrastructure interfaces.</param>
    /// <param name="compositionTypes">The resolved DI and composition builder types.</param>
    /// <returns><see langword="true" /> when the context is composition, hosting, or DI registration; otherwise, <see langword="false" />.</returns>
    private static bool IsCompositionOrHostingContext(
        IInvocationOperation invocation,
        ISymbol enclosingSymbol,
        INamedTypeSymbol containingType,
        ImmutableArray<INamedTypeSymbol> hostingInterfaces,
        ImmutableArray<INamedTypeSymbol> compositionTypes)
    {
        if (ImplementsAny(containingType, hostingInterfaces) ||
            IsPlatformOrInfrastructureContext(containingType))
        {
            return true;
        }

        var typeName = containingType.Name;

        if (typeName is "Program" or "Startup" or "DependencyInjection" or "CompositionRoot" ||
            typeName.EndsWith("ServiceCollectionExtensions", StringComparison.Ordinal) ||
            typeName.EndsWith("HostExtensions", StringComparison.Ordinal) ||
            typeName.EndsWith("HostBuilderExtensions", StringComparison.Ordinal) ||
            typeName.EndsWith("ApplicationBuilderExtensions", StringComparison.Ordinal) ||
            typeName.EndsWith("EndpointRouteBuilderExtensions", StringComparison.Ordinal) ||
            typeName.EndsWith("ModuleExtensions", StringComparison.Ordinal) ||
            typeName.EndsWith("ModuleBuilder", StringComparison.Ordinal) ||
            typeName.EndsWith("CompositionRoot", StringComparison.Ordinal) ||
            typeName.EndsWith("DependencyInjection", StringComparison.Ordinal))
        {
            return true;
        }

        if (enclosingSymbol is IMethodSymbol method)
        {
            if (method.Name is "Main" or "<Main>$" or "ConfigureServices" or "ConfigureContainer")
            {
                return true;
            }

            if (MatchesAny(method.ReturnType, compositionTypes))
            {
                return true;
            }

            foreach (var parameter in method.Parameters)
            {
                if (MatchesAny(parameter.Type, compositionTypes))
                {
                    return true;
                }
            }
        }

        return IsInsideCompositionInvocation(invocation, compositionTypes);
    }

    /// <summary>
    ///     Determines whether the containing type belongs to a platform, infrastructure, hosting, web host, or test
    ///     assembly or a platform, infrastructure, or hosting namespace.
    /// </summary>
    /// <param name="containingType">The containing type symbol.</param>
    /// <returns><see langword="true" /> when the type resides in a platform, hosting, or infrastructure context; otherwise, <see langword="false" />.</returns>
    private static bool IsPlatformOrInfrastructureContext(INamedTypeSymbol containingType)
    {
        var assemblyName = containingType.ContainingAssembly?.Name;

        if (assemblyName is { Length: > 0 })
        {
            foreach (var name in InfrastructureAssemblyNames)
            {
                if (string.Equals(assemblyName, name, StringComparison.OrdinalIgnoreCase) ||
                    (assemblyName.Length > name.Length + 1 &&
                     assemblyName[assemblyName.Length - name.Length - 1] == '.' &&
                     assemblyName.EndsWith(name, StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }
        }

        for (var ns = containingType.ContainingNamespace; ns is { IsGlobalNamespace: false }; ns = ns.ContainingNamespace)
        {
            if (ns.Name is "Platform" or "Infrastructure" or "Hosting")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether the invocation sits inside an argument to a DI or module registration call.
    /// </summary>
    /// <param name="invocation">The service-resolution invocation operation.</param>
    /// <param name="compositionTypes">The resolved DI and composition builder types.</param>
    /// <returns><see langword="true" /> when an enclosing invocation operates on a composition type; otherwise, <see langword="false" />.</returns>
    private static bool IsInsideCompositionInvocation(
        IInvocationOperation invocation,
        ImmutableArray<INamedTypeSymbol> compositionTypes)
    {
        if (compositionTypes.IsEmpty)
        {
            return false;
        }

        for (var current = invocation.Parent; current is not null; current = current.Parent)
        {
            if (current is not IInvocationOperation parentInvocation)
            {
                continue;
            }

            var targetMethod = parentInvocation.TargetMethod;

            if (MatchesAny(targetMethod.ContainingType, compositionTypes) ||
                MatchesAny(targetMethod.ReturnType, compositionTypes))
            {
                return true;
            }

            foreach (var parameter in targetMethod.Parameters)
            {
                if (MatchesAny(parameter.Type, compositionTypes))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether <paramref name="type" /> implements any interface in <paramref name="interfaces" />.
    /// </summary>
    /// <param name="type">The candidate type symbol.</param>
    /// <param name="interfaces">The target interface symbols.</param>
    /// <returns><see langword="true" /> when any interface is implemented; otherwise, <see langword="false" />.</returns>
    private static bool ImplementsAny(INamedTypeSymbol type, ImmutableArray<INamedTypeSymbol> interfaces)
    {
        if (interfaces.IsEmpty)
        {
            return false;
        }

        foreach (var candidate in type.AllInterfaces)
        {
            if (MatchesAny(candidate.OriginalDefinition, interfaces))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether <paramref name="type" /> matches any symbol in <paramref name="targets" />.
    /// </summary>
    /// <param name="type">The candidate type symbol.</param>
    /// <param name="targets">The target type symbols.</param>
    /// <returns><see langword="true" /> when matched; otherwise, <see langword="false" />.</returns>
    private static bool MatchesAny(ITypeSymbol? type, ImmutableArray<INamedTypeSymbol> targets)
    {
        if (type is null || targets.IsEmpty)
        {
            return false;
        }

        var original = type.OriginalDefinition;

        foreach (var target in targets)
        {
            if (SymbolEqualityComparer.Default.Equals(original, target))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether <paramref name="candidate" /> equals <paramref name="expected" /> when non-null.
    /// </summary>
    /// <param name="candidate">The candidate type symbol.</param>
    /// <param name="expected">The expected type symbol, or <see langword="null" />.</param>
    /// <returns><see langword="true" /> when both are non-null and equal; otherwise, <see langword="false" />.</returns>
    private static bool MatchesSymbol(ITypeSymbol candidate, INamedTypeSymbol? expected)
    {
        return expected is not null && SymbolEqualityComparer.Default.Equals(candidate, expected);
    }
}
