using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports query handlers that depend on side-effecting mediators or durable writers.
/// </summary>
/// <remarks>
///     Constructor parameters, fields, and properties are inspected, including members inherited from base handler
///     classes. Ordinary method parameters are not dependencies: a helper that takes a mediator receives it from its
///     caller rather than from injection, so such parameters stay silent. Depending on <c>IQueryMediator</c> is
///     allowed: a nested query reads through the provider's own pipeline without a side effect.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class QueryHandlerImpurityAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.QueryHandlerImpurity];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(RegisterQueryHandlerAnalysis);
    }

    /// <summary>
    ///     Registers the per-type analysis when the compilation references a query handler contract and at least one
    ///     impure dependency contract.
    /// </summary>
    /// <param name="context">The compilation start analysis context.</param>
    /// <remarks>
    ///     The impure dependency symbols come from the shared per-compilation table in
    ///     <see cref="LiteBusKnownSymbols.QueryHandlerImpureDependencies" />, resolved once instead of once per
    ///     inspected member. A compilation with no query handler contract or no resolved impure dependency registers
    ///     no action and reports nothing.
    /// </remarks>
    private static void RegisterQueryHandlerAnalysis(CompilationStartAnalysisContext context)
    {
        var symbols = LiteBusCompilationCache.Get(context.Compilation).Symbols;

        var hasReadOnlyHandlerContract =
            symbols.IQueryHandler is not null ||
            symbols.IStreamQueryHandler is not null ||
            (symbols.IReadOnlyMessage is not null &&
             (symbols.IAsyncMessageHandler is not null ||
              symbols.IAsyncMessageHandlerWithResult is not null ||
              symbols.IMessageHandlerWithResult is not null ||
              symbols.IStreamMessageHandler is not null));

        if (!hasReadOnlyHandlerContract)
        {
            return;
        }

        if (symbols.QueryHandlerImpureDependencies.IsEmpty)
        {
            return;
        }

        context.RegisterSymbolAction(
            symbolContext => AnalyzeNamedType(symbolContext, symbols),
            SymbolKind.NamedType);
    }

    /// <summary>
    ///     Reports impure dependencies declared on query handlers.
    /// </summary>
    /// <param name="context">The symbol analysis context.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    private static void AnalyzeNamedType(SymbolAnalysisContext context, LiteBusKnownSymbols symbols)
    {
        if (context.Symbol is not INamedTypeSymbol handlerType)
        {
            return;
        }

        if (!ImplementsAnyQueryHandler(handlerType, symbols))
        {
            return;
        }

        var reportedDependencies = new HashSet<string>(StringComparer.Ordinal);

        for (INamedTypeSymbol? current = handlerType;
            current is not null && current.SpecialType != SpecialType.System_Object;
            current = current.BaseType)
        {
            AnalyzeMembers(context, handlerType, current, symbols, reportedDependencies);
        }
    }

    /// <summary>
    ///     Reports impure dependencies declared on one level of the handler type hierarchy.
    /// </summary>
    /// <param name="context">The symbol analysis context.</param>
    /// <param name="handlerType">The query handler type symbol.</param>
    /// <param name="declaringType">The hierarchy level whose members are inspected.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <param name="reportedDependencies">The impure dependency metadata names already reported.</param>
    private static void AnalyzeMembers(
        SymbolAnalysisContext context,
        INamedTypeSymbol handlerType,
        INamedTypeSymbol declaringType,
        LiteBusKnownSymbols symbols,
        HashSet<string> reportedDependencies)
    {
        foreach (var member in declaringType.GetMembers())
        {
            switch (member)
            {
                case IMethodSymbol { MethodKind: MethodKind.Constructor } constructor:
                    AnalyzeParameters(context, handlerType, constructor.Parameters, symbols, reportedDependencies);
                    break;
                case IFieldSymbol field:
                    ReportIfImpure(context, handlerType, field.Type, field.Locations.FirstOrDefault(), symbols, reportedDependencies);
                    break;
                case IPropertySymbol property:
                    ReportIfImpure(context, handlerType, property.Type, property.Locations.FirstOrDefault(), symbols, reportedDependencies);
                    break;
            }
        }
    }

    /// <summary>
    ///     Determines whether the handler type implements a query handler or a messaging handler for a read-only
    ///     message.
    /// </summary>
    /// <param name="handlerType">The handler type symbol.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <returns><see langword="true" /> when the type handles a query or <c>IReadOnlyMessage</c>.</returns>
    private static bool ImplementsAnyQueryHandler(INamedTypeSymbol handlerType, LiteBusKnownSymbols symbols)
    {
        foreach (var candidate in handlerType.AllInterfaces)
        {
            var original = candidate.OriginalDefinition;

            if (symbols.IQueryHandler is not null &&
                SymbolEqualityComparer.Default.Equals(original, symbols.IQueryHandler))
            {
                return true;
            }

            if (symbols.IStreamQueryHandler is not null &&
                SymbolEqualityComparer.Default.Equals(original, symbols.IStreamQueryHandler))
            {
                return true;
            }

            if (candidate.TypeArguments.Length > 0 &&
                IsMessagingMainHandlerContract(original, symbols) &&
                CommandHandlerAnalysis.IsReadOnlyMessage(candidate.TypeArguments[0], symbols))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether the open generic interface definition is a messaging-level main handler contract.
    /// </summary>
    /// <param name="interfaceDefinition">The open generic interface definition to test.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <returns><see langword="true" /> when the interface is a messaging-level main handler contract.</returns>
    private static bool IsMessagingMainHandlerContract(INamedTypeSymbol interfaceDefinition, LiteBusKnownSymbols symbols)
    {
        return (symbols.IAsyncMessageHandler is not null &&
                SymbolEqualityComparer.Default.Equals(interfaceDefinition, symbols.IAsyncMessageHandler)) ||
               (symbols.IAsyncMessageHandlerWithResult is not null &&
                SymbolEqualityComparer.Default.Equals(interfaceDefinition, symbols.IAsyncMessageHandlerWithResult)) ||
               (symbols.IMessageHandlerWithResult is not null &&
                SymbolEqualityComparer.Default.Equals(interfaceDefinition, symbols.IMessageHandlerWithResult)) ||
               (symbols.IStreamMessageHandler is not null &&
                SymbolEqualityComparer.Default.Equals(interfaceDefinition, symbols.IStreamMessageHandler));
    }

    /// <summary>
    ///     Reports impure dependency types used by constructor parameters.
    /// </summary>
    /// <param name="context">The symbol analysis context.</param>
    /// <param name="handlerType">The query handler type symbol.</param>
    /// <param name="parameters">The parameters to inspect.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <param name="reportedDependencies">The impure dependency metadata names already reported.</param>
    private static void AnalyzeParameters(
        SymbolAnalysisContext context,
        INamedTypeSymbol handlerType,
        ImmutableArray<IParameterSymbol> parameters,
        LiteBusKnownSymbols symbols,
        HashSet<string> reportedDependencies)
    {
        foreach (var parameter in parameters)
        {
            ReportIfImpure(context, handlerType, parameter.Type, parameter.Locations.FirstOrDefault(), symbols, reportedDependencies);
        }
    }

    /// <summary>
    ///     Reports a diagnostic when the dependency type is impure.
    /// </summary>
    /// <param name="context">The symbol analysis context.</param>
    /// <param name="handlerType">The query handler type symbol.</param>
    /// <param name="dependencyType">The dependency type symbol.</param>
    /// <param name="location">The diagnostic location.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <param name="reportedDependencies">The impure dependency metadata names already reported.</param>
    private static void ReportIfImpure(
        SymbolAnalysisContext context,
        INamedTypeSymbol handlerType,
        ITypeSymbol dependencyType,
        Location? location,
        LiteBusKnownSymbols symbols,
        HashSet<string> reportedDependencies)
    {
        var dependencyMetadataName = GetImpureDependencyMetadataName(dependencyType, symbols);

        if (dependencyMetadataName is null)
        {
            return;
        }

        if (!reportedDependencies.Add(dependencyMetadataName))
        {
            return;
        }

        var diagnosticLocation = LiteBusSymbols.GetDiagnosticLocation(
            context.Compilation,
            location ?? Location.None);

        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.QueryHandlerImpurity,
            diagnosticLocation,
            handlerType.Name,
            dependencyMetadataName));
    }

    /// <summary>
    ///     Gets the impure dependency metadata name implemented by the dependency type, if any.
    /// </summary>
    /// <param name="dependencyType">The dependency type symbol.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <returns>The impure dependency metadata name, if matched.</returns>
    /// <remarks>
    ///     Membership is tested against the cached
    ///     <see cref="LiteBusKnownSymbols.QueryHandlerImpureDependencies" /> set, so one inspection costs one hash
    ///     lookup for the dependency type itself and one per implemented interface. The matched symbol supplies the
    ///     metadata name reported in the diagnostic, which keeps the generic arity marker intact.
    /// </remarks>
    private static string? GetImpureDependencyMetadataName(ITypeSymbol dependencyType, LiteBusKnownSymbols symbols)
    {
        if (dependencyType is INamedTypeSymbol namedDependency)
        {
            var direct = namedDependency.OriginalDefinition;

            if (symbols.QueryHandlerImpureDependencies.Contains(direct))
            {
                return LiteBusSymbols.GetMetadataName(direct);
            }
        }

        foreach (var candidate in dependencyType.AllInterfaces)
        {
            var original = candidate.OriginalDefinition;

            if (symbols.QueryHandlerImpureDependencies.Contains(original))
            {
                return LiteBusSymbols.GetMetadataName(original);
            }
        }

        return null;
    }
}
