using System.Collections.Immutable;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports command and query types that neither declare a required metadata value nor carry an
///     exemption for it.
/// </summary>
/// <remarks>
///     <para>
///         This rule generalizes <c>LB1018</c> to any metadata value type the project requires. Name the value
///         types in <c>.editorconfig</c> and enable the rule, as shown in the example.
///     </para>
///     <para>
///         A message satisfies the requirement with a definition class or a catalog source declaring the value, with
///         an attribute annotated <c>[MessageDeclaration(typeof(TValue))]</c>, or with an exemption annotated
///         <c>[DeclarationExempt(typeof(TValue), "rationale")]</c>. A declaration written for a base type or a marker
///         interface covers the messages beneath it.
///     </para>
///     <para>
///         Each message is judged in the compilation that declares its main handler. A referenced message handled
///         here is reported at its handler. A message with no handler in any compilation is left to
///         <c>RequireDeclaration&lt;TValue&gt;()</c> at composition, which also covers messages registered from an
///         assembly this compilation never saw.
///     </para>
/// </remarks>
/// <example>
///     Require two declaration values for every command and query message:
///     <code>
/// [*.cs]
/// litebus_required_declarations = Entro.Security.RequiredPermission, Entro.Compliance.RetentionClass
/// dotnet_diagnostic.LB1020.severity = warning
///     </code>
/// </example>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MissingDeclarationAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
    [
        DiagnosticDescriptors.MissingDeclaration,
        DiagnosticDescriptors.UnresolvedRequiredDeclaration
    ];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(AnalyzeCompilationStart);
    }

    /// <summary>
    ///     Registers declaration fact and option collection for the compilation.
    /// </summary>
    /// <param name="context">The compilation start analysis context.</param>
    /// <remarks>
    ///     The syntax tree and compilation-end actions are always registered so configured names are collected in any
    ///     project. LB1021 is reported only when the compilation references the LiteBus message markers, the same
    ///     condition the analyzer uses to look for messages. A project with no LiteBus messaging references has no
    ///     messages to check, so a typo in a shared configuration stays silent there.
    /// </remarks>
    private static void AnalyzeCompilationStart(CompilationStartAnalysisContext context)
    {
        var cache = LiteBusCompilationCache.Get(context.Compilation);
        var symbols = cache.Symbols.Declarations;
        var collector = new DeclarationCollector();
        string[] globalNames = [];

        if (context.Options.AnalyzerConfigOptionsProvider.GlobalOptions
            .TryGetValue(DeclarationAnalysis.RequiredDeclarationsOption, out var globalValue))
        {
            globalNames = DeclarationAnalysis.SplitConfiguredNames(globalValue);
        }

        if (symbols.HasMessageMarkers)
        {
            context.RegisterSymbolAction(
                symbolContext => DeclarationAnalysis.AnalyzeNamedType(symbolContext, collector, symbols),
                SymbolKind.NamedType);

            if (symbols.Declarations is not null ||
                (symbols.DeclarationCatalog is not null && symbols.CatalogSourceContract is not null))
            {
                context.RegisterSyntaxNodeAction(
                    nodeContext => AnalyzeDescribeMethods(nodeContext, collector, symbols),
                    SyntaxKind.MethodDeclaration);
            }
        }

        context.RegisterSyntaxTreeAction(treeContext => DeclarationAnalysis.CollectTreeOptions(treeContext, collector));

        context.RegisterCompilationEndAction(
            endContext => ReportUndeclared(endContext, cache, collector, symbols, globalNames));
    }

    /// <summary>
    ///     Records what one method body declares through either <c>Describe</c> shape.
    /// </summary>
    /// <param name="context">The syntax node analysis context.</param>
    /// <param name="collector">The collector holding the compilation's facts.</param>
    /// <param name="symbols">The resolved declaration symbols.</param>
    /// <remarks>
    ///     One callback visits each method declaration once and dispatches to the definition reader and the catalog
    ///     reader. Each reader filters on its own parameter type, so a method matches at most one shape.
    /// </remarks>
    private static void AnalyzeDescribeMethods(
        SyntaxNodeAnalysisContext context,
        DeclarationCollector collector,
        DeclarationSymbols symbols)
    {
        if (symbols.Declarations is not null)
        {
            DeclarationAnalysis.AnalyzeDescribeMethod(context, collector, symbols);
        }

        if (symbols.DeclarationCatalog is not null && symbols.CatalogSourceContract is not null)
        {
            DeclarationAnalysis.AnalyzeCatalogDescribeMethod(context, collector, symbols);
        }
    }

    private static void ReportUndeclared(
        CompilationAnalysisContext context,
        LiteBusCompilationCache cache,
        DeclarationCollector collector,
        DeclarationSymbols symbols,
        string[] globalNames)
    {
        var configured = DeclarationAnalysis.MergeConfiguredNames(globalNames, collector, context.Compilation);

        if (configured.Count == 0)
        {
            return;
        }

        foreach (var name in configured)
        {
            context.CancellationToken.ThrowIfCancellationRequested();

            var valueType = cache.GetTypeByMetadataName(name);

            if (valueType is null)
            {
                // A project with no message markers has no messages to check, so a typo in a shared
                // .editorconfig stays silent there. Report it where messages are present: skipping an
                // unresolvable name would disable the requirement it configures.
                if (symbols.HasMessageMarkers)
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        DiagnosticDescriptors.UnresolvedRequiredDeclaration,
                        Location.None,
                        name));
                }

                continue;
            }

            foreach (var message in DeclarationAnalysis.CollectUndeclared(
                         context.Compilation,
                         collector,
                         symbols,
                         valueType,
                         context.CancellationToken))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    DiagnosticDescriptors.MissingDeclaration,
                    LiteBusSymbols.GetDiagnosticLocation(context.Compilation, message.Location),
                    message.MessageType.Name,
                    valueType.Name));
            }
        }
    }
}
