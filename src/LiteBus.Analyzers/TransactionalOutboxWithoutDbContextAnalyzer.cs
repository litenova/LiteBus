using System;
using System.Collections.Immutable;
using System.Linq;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports constructors that inject transactional outbox storage without a database context.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TransactionalOutboxWithoutDbContextAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.TransactionalOutboxWithoutDbContext];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(AnalyzeCompilationStart);
    }

    /// <summary>
    ///     Registers the per-type analysis when the compilation references transactional outbox storage.
    /// </summary>
    /// <param name="context">The compilation start analysis context.</param>
    private static void AnalyzeCompilationStart(CompilationStartAnalysisContext context)
    {
        var symbols = LiteBusCompilationCache.Get(context.Compilation).Symbols;
        var transactionalOutboxStore = symbols.ITransactionalOutboxStore;

        if (transactionalOutboxStore is null)
        {
            return;
        }

        var efCoreDbContext = symbols.EfCoreDbContext;

        context.RegisterSymbolAction(
            symbolContext => AnalyzeNamedType(symbolContext, transactionalOutboxStore, efCoreDbContext),
            SymbolKind.NamedType);
    }

    /// <summary>
    ///     Reports constructors that inject transactional outbox storage without a database context.
    /// </summary>
    /// <param name="context">The symbol analysis context.</param>
    /// <param name="transactionalOutboxStore">The transactional outbox store symbol resolved for this compilation.</param>
    /// <param name="efCoreDbContext">The Entity Framework Core <c>DbContext</c> symbol, when referenced.</param>
    private static void AnalyzeNamedType(
        SymbolAnalysisContext context,
        INamedTypeSymbol transactionalOutboxStore,
        INamedTypeSymbol? efCoreDbContext)
    {
        if (context.Symbol is not INamedTypeSymbol typeSymbol)
        {
            return;
        }

        foreach (var constructor in typeSymbol.InstanceConstructors.Where(ctor => ctor.DeclaredAccessibility == Accessibility.Public))
        {
            var hasTransactionalOutbox = constructor.Parameters.Any(parameter => Implements(parameter.Type, transactionalOutboxStore));

            if (!hasTransactionalOutbox)
            {
                continue;
            }

            var hasDbContext = constructor.Parameters.Any(parameter => InheritsFromDbContext(parameter.Type, efCoreDbContext));

            if (hasDbContext)
            {
                continue;
            }

            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.TransactionalOutboxWithoutDbContext,
                constructor.Locations.FirstOrDefault() ?? typeSymbol.Locations.First(),
                typeSymbol.Name));
        }
    }

    /// <summary>
    ///     Determines whether the type implements the expected interface.
    /// </summary>
    /// <param name="type">The candidate type symbol.</param>
    /// <param name="expected">The expected interface symbol.</param>
    /// <returns><see langword="true" /> when the type implements the interface.</returns>
    private static bool Implements(ITypeSymbol type, INamedTypeSymbol expected)
    {
        return type.AllInterfaces.Any(candidate => SymbolEqualityComparer.Default.Equals(candidate, expected)) || SymbolEqualityComparer.Default.Equals(type, expected);
    }

    /// <summary>
    ///     Determines whether the type inherits from Entity Framework Core <c>DbContext</c>.
    /// </summary>
    /// <param name="type">The candidate type symbol.</param>
    /// <param name="efCoreDbContext">The cached Entity Framework Core <c>DbContext</c> symbol, when referenced.</param>
    /// <returns><see langword="true" /> when the type is or inherits from <c>DbContext</c>.</returns>
    /// <remarks>
    ///     The primary check compares each base type with the cached <c>DbContext</c> symbol. The fallback walks the
    ///     containing namespace segments without building a display string. Only a class in the
    ///     <c>Microsoft.EntityFrameworkCore</c> namespace counts under either check. A same-named application type,
    ///     or an interface named <c>DbContext</c>, carries no Entity Framework Core unit of work.
    /// </remarks>
    private static bool InheritsFromDbContext(ITypeSymbol type, INamedTypeSymbol? efCoreDbContext)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (efCoreDbContext is not null &&
                current is INamedTypeSymbol named &&
                SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, efCoreDbContext))
            {
                return true;
            }

            if (current is INamedTypeSymbol fallback &&
                fallback.TypeKind == TypeKind.Class &&
                string.Equals(fallback.Name, "DbContext", StringComparison.Ordinal) &&
                MatchesNamespace(fallback.ContainingNamespace, "Microsoft", "EntityFrameworkCore"))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether a namespace matches the expected segments without building a display string.
    /// </summary>
    /// <param name="namespaceSymbol">The candidate namespace symbol, or <see langword="null" /> when absent.</param>
    /// <param name="expectedSegments">The expected namespace segments from outermost to innermost.</param>
    /// <returns><see langword="true" /> when the namespace equals the expected dotted name.</returns>
    private static bool MatchesNamespace(INamespaceSymbol? namespaceSymbol, params string[] expectedSegments)
    {
        var current = namespaceSymbol;

        for (var index = expectedSegments.Length - 1; index >= 0; index--)
        {
            if (current is null || current.IsGlobalNamespace ||
                !string.Equals(current.Name, expectedSegments[index], StringComparison.Ordinal))
            {
                return false;
            }

            current = current.ContainingNamespace;
        }

        return current is { IsGlobalNamespace: true };
    }
}
