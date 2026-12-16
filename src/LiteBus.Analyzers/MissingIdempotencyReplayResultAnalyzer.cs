using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports keyed idempotency declarations for result-producing commands that do not set <c>ReplayResult = true</c>.
/// </summary>
/// <remarks>
///     <para>
///         <c>KeyedIdempotencyDeclaration.ReplayResult</c> defaults to <see langword="false" />, so a result-producing
///         command stores no response payload on first execution and throws <c>PipelineContractException</c> when a
///         duplicate delivery arrives unless <c>ReplayResult = true</c> is set or a custom typed
///         <c>IMessageShortcut&lt;TCommand, TResult&gt;</c> handles repeats.
///     </para>
///     <para>
///         This analyzer inspects <c>IIdempotencyDefinition&lt;TCommand&gt;</c>,
///         <c>IMessageDefinition&lt;TCommand, IdempotencyDeclaration&gt;</c>,
///         <c>IMessageDefinition&lt;TCommand&gt;.Describe</c>, and <c>IMultiMessageDefinition</c> catalog lambdas
///         where <c>TCommand</c> implements <c>ICommand&lt;TResult&gt;</c>. Only direct creations via
///         <c>IdempotencyDeclaration.KeyedBy</c>, <c>IdempotencyDeclaration.KeyedByContext</c>, or
///         <c>new KeyedIdempotencyDeclaration</c> are reported; exemptions, delegated helper calls, non-constant
///         <c>ReplayResult</c> assignments, and commands covered by a custom typed shortcut are skipped.
///     </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MissingIdempotencyReplayResultAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    ///     The name of the <c>Describe</c> method declared on message and catalog definitions.
    /// </summary>
    private const string DescribeMethodName = "Describe";

    /// <summary>
    ///     The name of the <c>Replace</c> method declared on message declaration catalogs.
    /// </summary>
    private const string ReplaceMethodName = "Replace";

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.MissingIdempotencyReplayResult];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(RegisterAnalysis);
    }

    /// <summary>
    ///     Registers per-symbol, per-syntax-node, and compilation-end actions when idempotency and result command
    ///     contracts are present in the compilation.
    /// </summary>
    /// <param name="context">The compilation start analysis context.</param>
    private static void RegisterAnalysis(CompilationStartAnalysisContext context)
    {
        var cache = LiteBusCompilationCache.Get(context.Compilation);
        var symbols = cache.Symbols;

        if (symbols.IdempotencyDeclaration is null ||
            symbols.KeyedIdempotencyDeclaration is null ||
            symbols.ICommandWithResult is null)
        {
            return;
        }

        var collector = new FactCollector();

        context.RegisterSymbolAction(
            symbolContext => AnalyzeNamedType(symbolContext, symbols, collector),
            SymbolKind.NamedType);

        context.RegisterSyntaxNodeAction(
            nodeContext => AnalyzePropertyDeclaration(nodeContext, symbols, collector),
            SyntaxKind.PropertyDeclaration);

        if (symbols.Declarations.Declarations is not null)
        {
            context.RegisterSyntaxNodeAction(
                nodeContext => AnalyzeDescribeMethod(nodeContext, symbols, collector),
                SyntaxKind.MethodDeclaration);
        }

        context.RegisterCompilationEndAction(
            endContext => ReportMissingReplayResults(endContext, cache, collector));
    }

    /// <summary>
    ///     Collects custom typed shortcuts and result-command idempotency definitions declared on one source type.
    /// </summary>
    /// <param name="context">The symbol analysis context.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <param name="collector">The per-compilation fact collector.</param>
    private static void AnalyzeNamedType(
        SymbolAnalysisContext context,
        LiteBusKnownSymbols symbols,
        FactCollector collector)
    {
        if (context.Symbol is not INamedTypeSymbol type ||
            !SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, context.Compilation.Assembly))
        {
            return;
        }

        if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct))
        {
            return;
        }

        if (!type.IsAbstract && symbols.IMessageShortcutTyped is not null)
        {
            foreach (var iface in type.AllInterfaces)
            {
                if (iface.IsGenericType &&
                    SymbolEqualityComparer.Default.Equals(iface.OriginalDefinition, symbols.IMessageShortcutTyped) &&
                    iface.TypeArguments.Length == 2 &&
                    iface.TypeArguments[0] is INamedTypeSymbol shortcutMessage &&
                    !IsBuiltInIdempotencyShortcut(type))
                {
                    collector.CustomShortcutMessages.Add(shortcutMessage);
                }
            }
        }

        if (type.IsAbstract)
        {
            return;
        }

        var declarations = symbols.Declarations;
        HashSet<INamedTypeSymbol>? coveredCommands = null;

        foreach (var iface in type.AllInterfaces)
        {
            if (!iface.IsGenericType)
            {
                continue;
            }

            var original = iface.OriginalDefinition;

            if (declarations.DefinitionContract is not null &&
                SymbolEqualityComparer.Default.Equals(original, declarations.DefinitionContract) &&
                iface.TypeArguments.Length == 2 &&
                SymbolEqualityComparer.Default.Equals(iface.TypeArguments[1], symbols.IdempotencyDeclaration) &&
                iface.TypeArguments[0] is INamedTypeSymbol keyedCommand)
            {
                if (TryGetCommandResultType(keyedCommand, symbols.ICommandWithResult!) is { } resultType)
                {
                    var implementation = ResolveKeyedDefinitionProperty(type, iface, keyedCommand, symbols);

                    if (implementation is not null)
                    {
                        coveredCommands ??= new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
                        coveredCommands.Add(keyedCommand);
                        collector.KeyedDefinitions.Add((keyedCommand, resultType, implementation.OriginalDefinition));
                    }
                }

                continue;
            }

            if (declarations.DescribingContract is not null &&
                declarations.Declarations is not null &&
                SymbolEqualityComparer.Default.Equals(original, declarations.DescribingContract) &&
                iface.TypeArguments.Length == 1 &&
                iface.TypeArguments[0] is INamedTypeSymbol describedCommand)
            {
                if (TryGetCommandResultType(describedCommand, symbols.ICommandWithResult!) is { } resultType)
                {
                    var describeMember = iface.GetMembers(DescribeMethodName)
                        .OfType<IMethodSymbol>()
                        .FirstOrDefault();

                    if (describeMember is not null &&
                        type.FindImplementationForInterfaceMember(describeMember) is IMethodSymbol implMethod &&
                        implMethod.ContainingType.TypeKind != TypeKind.Interface)
                    {
                        collector.DescribingDefinitions.Add(
                            (describedCommand, resultType, implMethod.OriginalDefinition));
                    }
                }
            }
        }

        if (symbols.IIdempotencyDefinition is null)
        {
            return;
        }

        foreach (var iface in type.AllInterfaces)
        {
            if (!iface.IsGenericType ||
                !SymbolEqualityComparer.Default.Equals(iface.OriginalDefinition, symbols.IIdempotencyDefinition) ||
                iface.TypeArguments.Length != 1 ||
                iface.TypeArguments[0] is not INamedTypeSymbol commandType)
            {
                continue;
            }

            if (coveredCommands is not null && coveredCommands.Contains(commandType))
            {
                continue;
            }

            if (TryGetCommandResultType(commandType, symbols.ICommandWithResult!) is not { } resultType)
            {
                continue;
            }

            var idempotencyMember = iface.GetMembers("Idempotency")
                .OfType<IPropertySymbol>()
                .FirstOrDefault();

            if (idempotencyMember is not null &&
                type.FindImplementationForInterfaceMember(idempotencyMember) is IPropertySymbol implProp &&
                implProp.ContainingType.TypeKind != TypeKind.Interface)
            {
                collector.KeyedDefinitions.Add((commandType, resultType, implProp.OriginalDefinition));
            }
        }
    }

    /// <summary>
    ///     Resolves the property implementing <c>IMessageDefinition&lt;TCommand, IdempotencyDeclaration&gt;.Value</c> or
    ///     <c>IIdempotencyDefinition&lt;TCommand&gt;.Idempotency</c> on <paramref name="type" />.
    /// </summary>
    /// <param name="type">The concrete definition type.</param>
    /// <param name="definitionInterface">The constructed <c>IMessageDefinition&lt;TCommand, IdempotencyDeclaration&gt;</c> interface.</param>
    /// <param name="commandType">The described command type.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <returns>The implementing property symbol, or <see langword="null" /> when no source implementation exists.</returns>
    private static IPropertySymbol? ResolveKeyedDefinitionProperty(
        INamedTypeSymbol type,
        INamedTypeSymbol definitionInterface,
        INamedTypeSymbol commandType,
        LiteBusKnownSymbols symbols)
    {
        var valueMember = definitionInterface.GetMembers("Value")
            .OfType<IPropertySymbol>()
            .FirstOrDefault();

        if (valueMember is not null &&
            type.FindImplementationForInterfaceMember(valueMember) is IPropertySymbol valueImpl &&
            valueImpl.ContainingType.TypeKind != TypeKind.Interface)
        {
            return valueImpl;
        }

        if (symbols.IIdempotencyDefinition is null)
        {
            return null;
        }

        foreach (var candidate in type.AllInterfaces)
        {
            if (!candidate.IsGenericType ||
                !SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, symbols.IIdempotencyDefinition) ||
                candidate.TypeArguments.Length != 1 ||
                !SymbolEqualityComparer.Default.Equals(candidate.TypeArguments[0], commandType))
            {
                continue;
            }

            var idempotencyMember = candidate.GetMembers("Idempotency")
                .OfType<IPropertySymbol>()
                .FirstOrDefault();

            if (idempotencyMember is not null &&
                type.FindImplementationForInterfaceMember(idempotencyMember) is IPropertySymbol idempotencyImpl &&
                idempotencyImpl.ContainingType.TypeKind != TypeKind.Interface)
            {
                return idempotencyImpl;
            }
        }

        return null;
    }

    /// <summary>
    ///     Inspects an <c>Idempotency</c> or <c>Value</c> property declaration for direct keyed idempotency expressions
    ///     that omit <c>ReplayResult = true</c>.
    /// </summary>
    /// <param name="context">The syntax node analysis context.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <param name="collector">The per-compilation fact collector.</param>
    private static void AnalyzePropertyDeclaration(
        SyntaxNodeAnalysisContext context,
        LiteBusKnownSymbols symbols,
        FactCollector collector)
    {
        var property = (PropertyDeclarationSyntax) context.Node;
        var name = property.Identifier.ValueText;

        if (!string.Equals(name, "Idempotency", StringComparison.Ordinal) &&
            !string.Equals(name, "Value", StringComparison.Ordinal))
        {
            return;
        }

        var expression = GetPropertyValueExpression(property);

        if (expression is null)
        {
            return;
        }

        if (context.SemanticModel.GetDeclaredSymbol(property, context.CancellationToken) is not IPropertySymbol symbol)
        {
            return;
        }

        if (!SymbolEqualityComparer.Default.Equals(symbol.Type, symbols.IdempotencyDeclaration) &&
            !SymbolEqualityComparer.Default.Equals(symbol.Type, symbols.KeyedIdempotencyDeclaration))
        {
            return;
        }

        var (isDirectKeyed, hasReplayResult) = AnalyzeDeclarationExpression(
            expression,
            context.SemanticModel,
            symbols,
            context.CancellationToken);

        if (isDirectKeyed && !hasReplayResult)
        {
            collector.AddMissingReplayResultProperty(symbol.OriginalDefinition, expression.GetLocation());
        }
    }

    /// <summary>
    ///     Inspects a <c>Describe</c> method on <c>IMessageDefinition&lt;TCommand&gt;</c> or
    ///     <c>IMultiMessageDefinition</c> for direct keyed idempotency declarations that omit <c>ReplayResult = true</c>.
    /// </summary>
    /// <param name="context">The syntax node analysis context.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <param name="collector">The per-compilation fact collector.</param>
    private static void AnalyzeDescribeMethod(
        SyntaxNodeAnalysisContext context,
        LiteBusKnownSymbols symbols,
        FactCollector collector)
    {
        var methodDeclaration = (MethodDeclarationSyntax) context.Node;

        if (!string.Equals(methodDeclaration.Identifier.ValueText, DescribeMethodName, StringComparison.Ordinal) ||
            methodDeclaration.ParameterList.Parameters.Count != 1 ||
            (methodDeclaration.Body is null && methodDeclaration.ExpressionBody is null))
        {
            return;
        }

        if (context.SemanticModel.GetDeclaredSymbol(methodDeclaration, context.CancellationToken) is not IMethodSymbol method ||
            method.Parameters.Length != 1)
        {
            return;
        }

        var declarations = symbols.Declarations.Declarations!;
        var parameterType = method.Parameters[0].Type;

        if (SymbolEqualityComparer.Default.Equals(parameterType, declarations))
        {
            RecordDescribeDeclarations(
                methodDeclaration,
                method,
                context.SemanticModel,
                symbols,
                collector,
                context.CancellationToken);
            return;
        }

        var catalog = symbols.Declarations.DeclarationCatalog;
        var catalogSource = symbols.Declarations.CatalogSourceContract;

        if (catalog is not null &&
            catalogSource is not null &&
            SymbolEqualityComparer.Default.Equals(parameterType, catalog) &&
            method.ContainingType is not null &&
            ImplementsCatalogSource(method.ContainingType, catalogSource))
        {
            RecordCatalogDeclarations(
                methodDeclaration,
                catalog,
                context.SemanticModel,
                symbols,
                collector,
                context.CancellationToken);
        }
    }

    /// <summary>
    ///     Records direct keyed idempotency declarations lacking <c>ReplayResult = true</c> inside an
    ///     <c>IMessageDefinition&lt;TCommand&gt;.Describe</c> method body.
    /// </summary>
    /// <param name="methodDeclaration">The <c>Describe</c> method syntax.</param>
    /// <param name="method">The declared <c>Describe</c> method symbol.</param>
    /// <param name="semanticModel">The semantic model for the syntax tree.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <param name="collector">The per-compilation fact collector.</param>
    /// <param name="cancellationToken">Cancels the analysis.</param>
    private static void RecordDescribeDeclarations(
        MethodDeclarationSyntax methodDeclaration,
        IMethodSymbol method,
        SemanticModel semanticModel,
        LiteBusKnownSymbols symbols,
        FactCollector collector,
        CancellationToken cancellationToken)
    {
        foreach (var invocation in methodDeclaration.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol called ||
                !IsDeclareIdempotencyCall(called, symbols))
            {
                continue;
            }

            var valueExpression = GetBoundArgumentExpression(called, invocation, "value") ??
                                  (invocation.ArgumentList.Arguments.Count == 1
                                      ? invocation.ArgumentList.Arguments[0].Expression
                                      : null);

            if (valueExpression is null)
            {
                continue;
            }

            var (isDirectKeyed, hasReplayResult) = AnalyzeDeclarationExpression(
                valueExpression,
                semanticModel,
                symbols,
                cancellationToken);

            if (isDirectKeyed && !hasReplayResult)
            {
                collector.AddMissingReplayResultDescribeLocation(
                    method.OriginalDefinition,
                    valueExpression.GetLocation());
            }
        }
    }

    /// <summary>
    ///     Records direct keyed idempotency declarations lacking <c>ReplayResult = true</c> inside an
    ///     <c>IMultiMessageDefinition.Describe</c> method body.
    /// </summary>
    /// <param name="methodDeclaration">The catalog <c>Describe</c> method syntax.</param>
    /// <param name="catalogSymbol">The <c>IMessageDeclarationCatalog</c> interface symbol.</param>
    /// <param name="semanticModel">The semantic model for the syntax tree.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <param name="collector">The per-compilation fact collector.</param>
    /// <param name="cancellationToken">Cancels the analysis.</param>
    private static void RecordCatalogDeclarations(
        MethodDeclarationSyntax methodDeclaration,
        INamedTypeSymbol catalogSymbol,
        SemanticModel semanticModel,
        LiteBusKnownSymbols symbols,
        FactCollector collector,
        CancellationToken cancellationToken)
    {
        foreach (var invocation in methodDeclaration.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol called ||
                !IsCallOnCatalog(called, catalogSymbol))
            {
                continue;
            }

            if (!string.Equals(called.Name, DescribeMethodName, StringComparison.Ordinal) &&
                !string.Equals(called.Name, ReplaceMethodName, StringComparison.Ordinal))
            {
                continue;
            }

            var describedCommand = GetDescribedCommand(invocation, called, semanticModel, cancellationToken);

            if (describedCommand is null)
            {
                continue;
            }

            var resultType = TryGetCommandResultType(describedCommand, symbols.ICommandWithResult!);

            if (resultType is null)
            {
                continue;
            }

            var lambda = GetCatalogLambda(invocation, called);

            if (lambda is null)
            {
                continue;
            }

            foreach (var lambdaInvocation in lambda.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (semanticModel.GetSymbolInfo(lambdaInvocation, cancellationToken).Symbol is not IMethodSymbol lambdaCalled ||
                    !IsDeclareIdempotencyCall(lambdaCalled, symbols))
                {
                    continue;
                }

                var valueExpression = GetBoundArgumentExpression(lambdaCalled, lambdaInvocation, "value") ??
                                      (lambdaInvocation.ArgumentList.Arguments.Count == 1
                                          ? lambdaInvocation.ArgumentList.Arguments[0].Expression
                                          : null);

                if (valueExpression is null)
                {
                    continue;
                }

                var (isDirectKeyed, hasReplayResult) = AnalyzeDeclarationExpression(
                    valueExpression,
                    semanticModel,
                    symbols,
                    cancellationToken);

                if (isDirectKeyed && !hasReplayResult)
                {
                    collector.CatalogFindings.Add((describedCommand, resultType, valueExpression.GetLocation()));
                }
            }
        }
    }

    /// <summary>
    ///     Reports <c>LB1032</c> at compilation end for every collected finding not covered by a custom typed shortcut.
    /// </summary>
    /// <param name="context">The compilation analysis context.</param>
    /// <param name="cache">The shared compilation cache.</param>
    /// <param name="collector">The per-compilation fact collector.</param>
    private static void ReportMissingReplayResults(
        CompilationAnalysisContext context,
        LiteBusCompilationCache cache,
        FactCollector collector)
    {
        if (collector.KeyedDefinitions.IsEmpty &&
            collector.DescribingDefinitions.IsEmpty &&
            collector.CatalogFindings.IsEmpty)
        {
            return;
        }

        List<(INamedTypeSymbol CommandType, ITypeSymbol ResultType, Location Location)> candidates = [];

        foreach (var keyed in collector.KeyedDefinitions)
        {
            context.CancellationToken.ThrowIfCancellationRequested();

            if (collector.TryGetMissingReplayResultPropertyLocations(keyed.PropertyOriginal, out var locations))
            {
                foreach (var location in locations)
                {
                    candidates.Add((keyed.CommandType, keyed.ResultType, location));
                }
            }
        }

        foreach (var describing in collector.DescribingDefinitions)
        {
            context.CancellationToken.ThrowIfCancellationRequested();

            if (collector.TryGetMissingReplayResultDescribeLocations(describing.MethodOriginal, out var locations))
            {
                foreach (var location in locations)
                {
                    candidates.Add((describing.CommandType, describing.ResultType, location));
                }
            }
        }

        foreach (var catalogFinding in collector.CatalogFindings)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            candidates.Add(catalogFinding);
        }

        if (candidates.Count == 0)
        {
            return;
        }

        var customShortcutMessages = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);

        foreach (var message in collector.CustomShortcutMessages)
        {
            customShortcutMessages.Add(message);
        }

        var referencedIndex = cache.GetReferencedAssemblyIndex(context.CancellationToken);

        foreach (var message in referencedIndex.CustomTypedShortcutMessages)
        {
            customShortcutMessages.Add(message);
        }

        var treeOrder = CompilationEndOrdering.GetSyntaxTreeOrder(context.Compilation);
        List<(INamedTypeSymbol CommandType, ITypeSymbol ResultType, Location Location)> uniqueFindings = [];
        var seen = new Dictionary<INamedTypeSymbol, HashSet<Location>>(SymbolEqualityComparer.Default);

        foreach (var candidate in candidates)
        {
            context.CancellationToken.ThrowIfCancellationRequested();

            if (IsCoveredByCustomShortcut(candidate.CommandType, customShortcutMessages))
            {
                continue;
            }

            if (!seen.TryGetValue(candidate.CommandType, out var locations))
            {
                locations = [];
                seen[candidate.CommandType] = locations;
            }

            if (locations.Add(candidate.Location))
            {
                uniqueFindings.Add(candidate);
            }
        }

        foreach (var finding in uniqueFindings
                     .OrderBy(item =>
                     {
                         var key = CompilationEndOrdering.GetOrderKey(item.Location, treeOrder);
                         return key?.TreeIndex ?? int.MaxValue;
                     })
                     .ThenBy(item =>
                     {
                         var key = CompilationEndOrdering.GetOrderKey(item.Location, treeOrder);
                         return key?.SpanStart ?? 0;
                     })
                     .ThenBy(item => LiteBusSymbols.GetMetadataName(item.CommandType), StringComparer.Ordinal))
        {
            context.CancellationToken.ThrowIfCancellationRequested();

            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.MissingIdempotencyReplayResult,
                LiteBusSymbols.GetDiagnosticLocation(context.Compilation, finding.Location),
                finding.CommandType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                finding.ResultType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
        }
    }

    /// <summary>
    ///     Analyzes a declaration expression to determine whether it directly creates a
    ///     <see cref="KeyedIdempotencyDeclaration" /> and whether <c>ReplayResult = true</c> (or a non-constant
    ///     expression) is set.
    /// </summary>
    /// <param name="expression">The expression producing the declaration value.</param>
    /// <param name="semanticModel">The semantic model for the syntax tree.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <param name="cancellationToken">Cancels the analysis.</param>
    /// <returns>
    ///     A tuple indicating whether the expression directly constructs a keyed declaration and whether
    ///     <c>ReplayResult</c> is covered.
    /// </returns>
    private static (bool IsDirectKeyedCreation, bool HasReplayResultSet) AnalyzeDeclarationExpression(
        ExpressionSyntax expression,
        SemanticModel semanticModel,
        LiteBusKnownSymbols symbols,
        CancellationToken cancellationToken)
    {
        switch (expression)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return AnalyzeDeclarationExpression(
                    parenthesized.Expression,
                    semanticModel,
                    symbols,
                    cancellationToken);

            case CastExpressionSyntax cast:
                return AnalyzeDeclarationExpression(
                    cast.Expression,
                    semanticModel,
                    symbols,
                    cancellationToken);

            case WithExpressionSyntax withExpression:
                {
                    var (isDirectKeyed, hasReplayResult) = AnalyzeDeclarationExpression(
                        withExpression.Expression,
                        semanticModel,
                        symbols,
                        cancellationToken);

                    if (!isDirectKeyed)
                    {
                        return (false, false);
                    }

                    hasReplayResult = ApplyReplayResultAssignments(
                        withExpression.Initializer.Expressions,
                        hasReplayResult,
                        semanticModel,
                        cancellationToken);

                    return (true, hasReplayResult);
                }

            case InvocationExpressionSyntax invocation:
                {
                    if (semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method)
                    {
                        return (false, false);
                    }

                    if ((string.Equals(method.Name, "KeyedBy", StringComparison.Ordinal) ||
                         string.Equals(method.Name, "KeyedByContext", StringComparison.Ordinal)) &&
                        SymbolEqualityComparer.Default.Equals(method.ContainingType, symbols.IdempotencyDeclaration))
                    {
                        return (true, false);
                    }

                    if ((string.Equals(method.Name, "WithFingerprint", StringComparison.Ordinal) ||
                         string.Equals(method.Name, "ReleaseClaimWhen", StringComparison.Ordinal)) &&
                        SymbolEqualityComparer.Default.Equals(method.ContainingType, symbols.KeyedIdempotencyDeclaration) &&
                        invocation.Expression is MemberAccessExpressionSyntax memberAccess)
                    {
                        return AnalyzeDeclarationExpression(
                            memberAccess.Expression,
                            semanticModel,
                            symbols,
                            cancellationToken);
                    }

                    return (false, false);
                }

            case ObjectCreationExpressionSyntax objectCreation:
                {
                    var createdType = semanticModel.GetTypeInfo(objectCreation, cancellationToken).Type;

                    if (!SymbolEqualityComparer.Default.Equals(createdType, symbols.KeyedIdempotencyDeclaration))
                    {
                        return (false, false);
                    }

                    var hasReplayResult = objectCreation.Initializer is not null &&
                        ApplyReplayResultAssignments(
                            objectCreation.Initializer.Expressions,
                            initialReplayResult: false,
                            semanticModel,
                            cancellationToken);

                    return (true, hasReplayResult);
                }

            case ImplicitObjectCreationExpressionSyntax implicitCreation:
                {
                    var createdType = semanticModel.GetTypeInfo(implicitCreation, cancellationToken).Type;

                    if (!SymbolEqualityComparer.Default.Equals(createdType, symbols.KeyedIdempotencyDeclaration))
                    {
                        return (false, false);
                    }

                    var hasReplayResult = implicitCreation.Initializer is not null &&
                        ApplyReplayResultAssignments(
                            implicitCreation.Initializer.Expressions,
                            initialReplayResult: false,
                            semanticModel,
                            cancellationToken);

                    return (true, hasReplayResult);
                }

            default:
                return (false, false);
        }
    }

    /// <summary>
    ///     Evaluates property initializer assignments in order to determine the effective <c>ReplayResult</c> state.
    /// </summary>
    /// <param name="expressions">The initializer expressions inside a <c>with</c> or object initializer.</param>
    /// <param name="initialReplayResult">The <c>ReplayResult</c> state inherited from the receiver expression.</param>
    /// <param name="semanticModel">The semantic model for the syntax tree.</param>
    /// <param name="cancellationToken">Cancels the analysis.</param>
    /// <returns>
    ///     <see langword="true" /> when <c>ReplayResult</c> is set to <see langword="true" /> or a non-constant
    ///     expression; otherwise, <see langword="false" />.
    /// </returns>
    private static bool ApplyReplayResultAssignments(
        SeparatedSyntaxList<ExpressionSyntax> expressions,
        bool initialReplayResult,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        var hasReplayResult = initialReplayResult;

        foreach (var item in expressions)
        {
            if (item is not AssignmentExpressionSyntax assignment ||
                assignment.Left is not IdentifierNameSyntax identifier ||
                !string.Equals(identifier.Identifier.ValueText, "ReplayResult", StringComparison.Ordinal))
            {
                continue;
            }

            var constant = semanticModel.GetConstantValue(assignment.Right, cancellationToken);

            if (constant.HasValue && constant.Value is bool boolValue)
            {
                hasReplayResult = boolValue;
            }
            else
            {
                // Treat non-constant expressions conservatively as covered to avoid false positives.
                hasReplayResult = true;
            }
        }

        return hasReplayResult;
    }

    /// <summary>
    ///     Extracts the single expression returned by a property declaration when it is directly readable.
    /// </summary>
    /// <param name="property">The property declaration syntax.</param>
    /// <returns>The value expression, or <see langword="null" /> when the body is multi-statement or absent.</returns>
    private static ExpressionSyntax? GetPropertyValueExpression(PropertyDeclarationSyntax property)
    {
        if (property.ExpressionBody is not null)
        {
            return property.ExpressionBody.Expression;
        }

        if (property.Initializer is not null)
        {
            return property.Initializer.Value;
        }

        if (property.AccessorList is null)
        {
            return null;
        }

        foreach (var accessor in property.AccessorList.Accessors)
        {
            if (!accessor.IsKind(SyntaxKind.GetAccessorDeclaration))
            {
                continue;
            }

            if (accessor.ExpressionBody is not null)
            {
                return accessor.ExpressionBody.Expression;
            }

            if (accessor.Body is { Statements.Count: 1 } body &&
                body.Statements[0] is ReturnStatementSyntax { Expression: { } returnExpression })
            {
                return returnExpression;
            }

            return null;
        }

        return null;
    }

    /// <summary>
    ///     Resolves the result type when <paramref name="commandType" /> implements <c>ICommand&lt;TResult&gt;</c>.
    /// </summary>
    /// <param name="commandType">The command type symbol.</param>
    /// <param name="commandWithResult">The <c>ICommand&lt;TResult&gt;</c> open generic interface symbol.</param>
    /// <returns>The result type argument, or <see langword="null" /> when the command produces no result.</returns>
    private static ITypeSymbol? TryGetCommandResultType(
        INamedTypeSymbol commandType,
        INamedTypeSymbol commandWithResult)
    {
        if (SymbolEqualityComparer.Default.Equals(commandType.OriginalDefinition, commandWithResult) &&
            commandType.TypeArguments.Length == 1)
        {
            return commandType.TypeArguments[0];
        }

        foreach (var candidate in commandType.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, commandWithResult) &&
                candidate.TypeArguments.Length == 1)
            {
                return candidate.TypeArguments[0];
            }
        }

        return null;
    }

    /// <summary>
    ///     Determines whether a command type is covered by a custom typed shortcut directly or through a base type or
    ///     implemented interface.
    /// </summary>
    /// <param name="commandType">The command type symbol.</param>
    /// <param name="customShortcutMessages">The message types covered by custom typed shortcuts.</param>
    /// <returns><see langword="true" /> when a custom typed shortcut covers the command; otherwise, <see langword="false" />.</returns>
    private static bool IsCoveredByCustomShortcut(
        INamedTypeSymbol commandType,
        HashSet<INamedTypeSymbol> customShortcutMessages)
    {
        if (customShortcutMessages.Count == 0)
        {
            return false;
        }

        if (customShortcutMessages.Contains(commandType))
        {
            return true;
        }

        for (var baseType = commandType.BaseType; baseType is not null; baseType = baseType.BaseType)
        {
            if (customShortcutMessages.Contains(baseType))
            {
                return true;
            }
        }

        foreach (var iface in commandType.AllInterfaces)
        {
            if (customShortcutMessages.Contains(iface))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether the shortcut type is LiteBus's built-in idempotency shortcut.
    /// </summary>
    /// <param name="type">The shortcut type symbol.</param>
    /// <returns><see langword="true" /> when the type is <c>IdempotentCommandShortcut</c>; otherwise, <see langword="false" />.</returns>
    private static bool IsBuiltInIdempotencyShortcut(INamedTypeSymbol type)
    {
        return string.Equals(type.Name, "IdempotentCommandShortcut", StringComparison.Ordinal) &&
               type.ContainingAssembly.Name.StartsWith("LiteBus", StringComparison.Ordinal);
    }

    /// <summary>
    ///     Determines whether an invocation calls <c>IMessageDeclarations.Declare</c> with an idempotency declaration
    ///     type argument.
    /// </summary>
    /// <param name="called">The invoked method symbol.</param>
    /// <param name="symbols">The pre-resolved compilation symbol table.</param>
    /// <returns><see langword="true" /> when the call declares an idempotency declaration; otherwise, <see langword="false" />.</returns>
    private static bool IsDeclareIdempotencyCall(IMethodSymbol called, LiteBusKnownSymbols symbols)
    {
        if (!string.Equals(called.Name, "Declare", StringComparison.Ordinal) ||
            called.TypeArguments.Length != 1)
        {
            return false;
        }

        var declarations = symbols.Declarations.Declarations!;

        if (called.ContainingType is null ||
            !SymbolEqualityComparer.Default.Equals(called.ContainingType.OriginalDefinition, declarations))
        {
            return false;
        }

        var valueType = called.TypeArguments[0];

        return SymbolEqualityComparer.Default.Equals(valueType, symbols.IdempotencyDeclaration) ||
               SymbolEqualityComparer.Default.Equals(valueType, symbols.KeyedIdempotencyDeclaration);
    }

    /// <summary>
    ///     Determines whether a type implements <c>IMultiMessageDefinition</c>.
    /// </summary>
    /// <param name="type">The candidate containing type.</param>
    /// <param name="contract">The <c>IMultiMessageDefinition</c> interface symbol.</param>
    /// <returns><see langword="true" /> when the type implements the catalog source contract; otherwise, <see langword="false" />.</returns>
    private static bool ImplementsCatalogSource(INamedTypeSymbol type, INamedTypeSymbol contract)
    {
        foreach (var candidate in type.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(candidate, contract))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether an invocation calls a member of <c>IMessageDeclarationCatalog</c>.
    /// </summary>
    /// <param name="called">The invoked method symbol.</param>
    /// <param name="catalog">The <c>IMessageDeclarationCatalog</c> interface symbol.</param>
    /// <returns><see langword="true" /> when the call targets the catalog; otherwise, <see langword="false" />.</returns>
    private static bool IsCallOnCatalog(IMethodSymbol called, INamedTypeSymbol catalog)
    {
        return called.ContainingType is not null &&
               SymbolEqualityComparer.Default.Equals(called.ContainingType.OriginalDefinition, catalog);
    }

    /// <summary>
    ///     Resolves the message type targeted by a catalog <c>Describe</c> or <c>Replace</c> call.
    /// </summary>
    /// <param name="invocation">The catalog invocation syntax.</param>
    /// <param name="called">The invoked catalog method symbol.</param>
    /// <param name="semanticModel">The semantic model for the syntax tree.</param>
    /// <param name="cancellationToken">Cancels the analysis.</param>
    /// <returns>The described message type, or <see langword="null" /> when it cannot be resolved statically.</returns>
    private static INamedTypeSymbol? GetDescribedCommand(
        InvocationExpressionSyntax invocation,
        IMethodSymbol called,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        if (called.TypeArguments.Length == 1 && called.TypeArguments[0] is INamedTypeSymbol generic)
        {
            return generic;
        }

        var messageTypeExpression = GetBoundArgumentExpression(called, invocation, "messageType") ??
                                    (invocation.ArgumentList.Arguments.Count == 2
                                        ? invocation.ArgumentList.Arguments[0].Expression
                                        : null);

        if (messageTypeExpression is TypeOfExpressionSyntax typeOf &&
            semanticModel.GetTypeInfo(typeOf.Type, cancellationToken).Type is INamedTypeSymbol typeOfTarget)
        {
            return typeOfTarget;
        }

        return null;
    }

    /// <summary>
    ///     Extracts the inline declaration lambda passed to a catalog <c>Describe</c> or <c>Replace</c> call.
    /// </summary>
    /// <param name="invocation">The catalog invocation syntax.</param>
    /// <param name="called">The invoked catalog method symbol.</param>
    /// <returns>The inline lambda expression, or <see langword="null" /> when a method group or variable is passed.</returns>
    private static ExpressionSyntax? GetCatalogLambda(InvocationExpressionSyntax invocation, IMethodSymbol called)
    {
        var arguments = invocation.ArgumentList.Arguments;

        if (arguments.Count == 0)
        {
            return null;
        }

        var expression = GetBoundArgumentExpression(called, invocation, "describe") ??
                         arguments[arguments.Count - 1].Expression;

        return expression is SimpleLambdaExpressionSyntax or ParenthesizedLambdaExpressionSyntax or AnonymousMethodExpressionSyntax
            ? expression
            : null;
    }

    /// <summary>
    ///     Gets the argument expression bound to one parameter of an invocation.
    /// </summary>
    /// <param name="method">The invoked method symbol.</param>
    /// <param name="invocation">The invocation syntax.</param>
    /// <param name="parameterName">The parameter name to resolve.</param>
    /// <returns>The bound argument expression, or <see langword="null" /> when not supplied.</returns>
    private static ExpressionSyntax? GetBoundArgumentExpression(
        IMethodSymbol method,
        InvocationExpressionSyntax invocation,
        string parameterName)
    {
        var positionalIndex = 0;

        foreach (var argument in invocation.ArgumentList.Arguments)
        {
            if (argument.NameColon is not null)
            {
                if (string.Equals(argument.NameColon.Name.Identifier.ValueText, parameterName, StringComparison.Ordinal))
                {
                    return argument.Expression;
                }

                continue;
            }

            if (positionalIndex < method.Parameters.Length &&
                string.Equals(method.Parameters[positionalIndex].Name, parameterName, StringComparison.Ordinal))
            {
                return argument.Expression;
            }

            positionalIndex++;
        }

        return null;
    }

    /// <summary>
    ///     Collects concurrent per-compilation facts for <see cref="MissingIdempotencyReplayResultAnalyzer" />.
    /// </summary>
    private sealed class FactCollector
    {
        /// <summary>
        ///     Records missing-replay property locations keyed by <see cref="IPropertySymbol.OriginalDefinition" />.
        /// </summary>
        private readonly ConcurrentDictionary<IPropertySymbol, ConcurrentBag<Location>> _missingReplayResultProperties =
            new(SymbolEqualityComparer.Default);

        /// <summary>
        ///     Records missing-replay <c>Describe</c> declaration locations keyed by <see cref="IMethodSymbol.OriginalDefinition" />.
        /// </summary>
        private readonly ConcurrentDictionary<IMethodSymbol, ConcurrentBag<Location>> _missingReplayResultDescribeMethods =
            new(SymbolEqualityComparer.Default);

        /// <summary>
        ///     Gets the command types covered by custom typed shortcuts declared in this compilation.
        /// </summary>
        internal ConcurrentBag<INamedTypeSymbol> CustomShortcutMessages { get; } = new();

        /// <summary>
        ///     Gets the keyed idempotency definitions for result commands paired with their implementing property.
        /// </summary>
        internal ConcurrentBag<(INamedTypeSymbol CommandType, ITypeSymbol ResultType, IPropertySymbol PropertyOriginal)>
            KeyedDefinitions
        { get; } = new();

        /// <summary>
        ///     Gets the describing definitions for result commands paired with their implementing <c>Describe</c> method.
        /// </summary>
        internal ConcurrentBag<(INamedTypeSymbol CommandType, ITypeSymbol ResultType, IMethodSymbol MethodOriginal)>
            DescribingDefinitions
        { get; } = new();

        /// <summary>
        ///     Gets the missing-replay findings collected directly from <c>IMultiMessageDefinition</c> catalog lambdas.
        /// </summary>
        internal ConcurrentBag<(INamedTypeSymbol CommandType, ITypeSymbol ResultType, Location Location)>
            CatalogFindings
        { get; } = new();

        /// <summary>
        ///     Records a direct keyed declaration expression location for a property implementation.
        /// </summary>
        /// <param name="propertyOriginal">The original definition of the implementing property.</param>
        /// <param name="location">The diagnostic location of the declaration expression.</param>
        internal void AddMissingReplayResultProperty(IPropertySymbol propertyOriginal, Location location)
        {
            var bag = _missingReplayResultProperties.GetOrAdd(
                propertyOriginal,
                static _ => new ConcurrentBag<Location>());
            bag.Add(location);
        }

        /// <summary>
        ///     Records a direct keyed declaration expression location inside a <c>Describe</c> method.
        /// </summary>
        /// <param name="methodOriginal">The original definition of the <c>Describe</c> method.</param>
        /// <param name="location">The diagnostic location of the declaration expression.</param>
        internal void AddMissingReplayResultDescribeLocation(IMethodSymbol methodOriginal, Location location)
        {
            var bag = _missingReplayResultDescribeMethods.GetOrAdd(
                methodOriginal,
                static _ => new ConcurrentBag<Location>());
            bag.Add(location);
        }

        /// <summary>
        ///     Attempts to retrieve recorded missing-replay locations for a property symbol.
        /// </summary>
        /// <param name="propertyOriginal">The original definition of the implementing property.</param>
        /// <param name="locations">When this method returns <see langword="true" />, the recorded locations.</param>
        /// <returns><see langword="true" /> when at least one location was recorded; otherwise, <see langword="false" />.</returns>
        internal bool TryGetMissingReplayResultPropertyLocations(
            IPropertySymbol propertyOriginal,
            out ConcurrentBag<Location> locations)
        {
            return _missingReplayResultProperties.TryGetValue(propertyOriginal, out locations);
        }

        /// <summary>
        ///     Attempts to retrieve recorded missing-replay locations for a <c>Describe</c> method symbol.
        /// </summary>
        /// <param name="methodOriginal">The original definition of the <c>Describe</c> method.</param>
        /// <param name="locations">When this method returns <see langword="true" />, the recorded locations.</param>
        /// <returns><see langword="true" /> when at least one location was recorded; otherwise, <see langword="false" />.</returns>
        internal bool TryGetMissingReplayResultDescribeLocations(
            IMethodSymbol methodOriginal,
            out ConcurrentBag<Location> locations)
        {
            return _missingReplayResultDescribeMethods.TryGetValue(methodOriginal, out locations);
        }
    }
}
