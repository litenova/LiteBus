using System.Collections.Immutable;
using System.Linq;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports a handler whose <c>[HandlerPriority]</c> value falls inside the range LiteBus reserves for the handlers
///     it ships.
/// </summary>
/// <remarks>
///     <para>
///         The reserved window exists so an application can position its handlers relative to LiteBus stages such as
///         the persistence writer and the audit writer. A value inside the window orders the handler against those
///         stages instead, which is almost never what the author meant, and the positions inside the window may be
///         reordered between releases.
///     </para>
///     <para>
///         The mistake is easy to make and silent: reaching for <c>HandlerPriorities.Persistence</c> to order two
///         application handlers against each other compiles and runs, and produces an ordering that has nothing to do
///         with the sibling it was meant to be ordered against.
///     </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ReservedHandlerPriorityAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    ///     The lowest priority reserved by LiteBus, mirroring <c>HandlerPriorities.ReservedFloor</c>.
    /// </summary>
    private const int ReservedFloor = 1_000_000;

    /// <summary>
    ///     The first priority above the reserved range, mirroring <c>HandlerPriorities.ReservedCeiling</c>.
    /// </summary>
    private const int ReservedCeiling = 2_000_000;

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.ReservedHandlerPriority];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(RegisterPriorityAnalysis);
    }

    /// <summary>
    ///     Registers the per-type analysis when the compilation references the priority attribute and a handler contract.
    /// </summary>
    /// <param name="context">The compilation start analysis context.</param>
    private static void RegisterPriorityAnalysis(CompilationStartAnalysisContext context)
    {
        var knownSymbols = LiteBusCompilationCache.Get(context.Compilation).Symbols;
        var attributeSymbol = knownSymbols.HandlerPriorityAttribute;

        if (attributeSymbol is null || !knownSymbols.HasAnyHandlerInterface)
        {
            return;
        }

        context.RegisterSymbolAction(
            symbolContext => AnalyzeType(symbolContext, attributeSymbol, knownSymbols),
            SymbolKind.NamedType);
    }

    /// <summary>
    ///     Reports a handler type whose handler priority falls inside the reserved range.
    /// </summary>
    /// <param name="context">The symbol analysis context.</param>
    /// <param name="attributeSymbol">The resolved <c>HandlerPriorityAttribute</c> symbol.</param>
    /// <param name="knownSymbols">The pre-resolved compilation symbol table.</param>
    /// <remarks>
    ///     Types that implement no handler interface are skipped: the attribute is inert there, so reporting an
    ///     ordering effect that does not exist would mislead.
    /// </remarks>
    private static void AnalyzeType(
        SymbolAnalysisContext context,
        INamedTypeSymbol attributeSymbol,
        LiteBusKnownSymbols knownSymbols)
    {
        var type = (INamedTypeSymbol) context.Symbol;

        var attribute = type
            .GetAttributes()
            .FirstOrDefault(candidate => SymbolEqualityComparer.Default.Equals(candidate.AttributeClass, attributeSymbol));

        if (attribute is null || attribute.ConstructorArguments.Length == 0)
        {
            return;
        }

        if (!HandlerAnalysis.IsHandlerType(type, knownSymbols))
        {
            return;
        }

        if (attribute.ConstructorArguments[0].Value is not int priority)
        {
            return;
        }

        if (priority < ReservedFloor || priority >= ReservedCeiling)
        {
            return;
        }

        var location = attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation()
                       ?? type.Locations.FirstOrDefault();

        if (location is null)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.ReservedHandlerPriority,
            location,
            type.Name,
            priority));
    }
}
