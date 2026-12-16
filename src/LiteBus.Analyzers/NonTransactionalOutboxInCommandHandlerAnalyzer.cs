using System.Collections.Immutable;
using System.Linq;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports command handlers that inject the non-transactional outbox.
/// </summary>
/// <remarks>
///     <para>
///         Inside a unit of work, <c>IOutbox.EnqueueAsync</c> writes and commits the envelope at once, so a later
///         rollback of the domain write still leaves a published event. <c>ITransactionalOutbox&lt;TContext&gt;</c>
///         (Entity Framework Core storage) or <c>ITransactionalOutbox</c> (Marten or PostgreSQL storage) stages the
///         envelope in the ambient transaction instead, so the outbox row commits with the domain write.
///     </para>
///     <para>
///         The rule reports only when the compilation can resolve the transactional outbox, because a compilation
///         without it has no transactional injection to switch to.
///     </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NonTransactionalOutboxInCommandHandlerAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.NonTransactionalOutboxInCommandHandler];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(AnalyzeCompilationStart);
    }

    /// <summary>
    ///     Registers the per-type analysis when the compilation resolves the outbox, a command handler contract, and
    ///     transactional outbox storage.
    /// </summary>
    /// <param name="context">The compilation start analysis context.</param>
    private static void AnalyzeCompilationStart(CompilationStartAnalysisContext context)
    {
        var cache = LiteBusCompilationCache.Get(context.Compilation);
        var symbols = cache.Symbols;
        var outbox = symbols.IOutbox;

        if (outbox is null)
        {
            return;
        }

        if (symbols.ICommandHandler is null && symbols.ICommandHandlerWithResult is null)
        {
            return;
        }

        var suggestedOutboxName = GetSuggestedTransactionalOutboxName(cache);

        if (suggestedOutboxName is null)
        {
            return;
        }

        var commandHandler = symbols.ICommandHandler;
        var commandHandlerWithResult = symbols.ICommandHandlerWithResult;

        context.RegisterSymbolAction(
            symbolContext => AnalyzeNamedType(symbolContext, outbox, commandHandler, commandHandlerWithResult, suggestedOutboxName),
            SymbolKind.NamedType);
    }

    /// <summary>
    ///     Reports public constructor parameters typed as the non-transactional outbox.
    /// </summary>
    /// <param name="context">The symbol analysis context.</param>
    /// <param name="outbox">The non-transactional outbox interface symbol resolved for this compilation.</param>
    /// <param name="commandHandler">The command handler contract symbol, when referenced.</param>
    /// <param name="commandHandlerWithResult">The command handler with result contract symbol, when referenced.</param>
    /// <param name="suggestedOutboxName">The transactional outbox type name the message suggests.</param>
    /// <remarks>
    ///     Only public constructors are inspected, matching the transactional-constructor rules: a private test-seam
    ///     constructor is never called by the container, so its parameters are not injected dependencies.
    /// </remarks>
    private static void AnalyzeNamedType(
        SymbolAnalysisContext context,
        INamedTypeSymbol outbox,
        INamedTypeSymbol? commandHandler,
        INamedTypeSymbol? commandHandlerWithResult,
        string suggestedOutboxName)
    {
        if (context.Symbol is not INamedTypeSymbol handlerType ||
            handlerType.TypeKind != TypeKind.Class ||
            !SymbolEqualityComparer.Default.Equals(handlerType.ContainingAssembly, context.Compilation.Assembly))
        {
            return;
        }

        if (!IsCommandHandler(handlerType, commandHandler, commandHandlerWithResult))
        {
            return;
        }

        foreach (var constructor in handlerType.InstanceConstructors.Where(constructor => constructor.DeclaredAccessibility == Accessibility.Public))
        {
            foreach (var parameter in constructor.Parameters)
            {
                ReportIfNonTransactionalOutbox(context, handlerType, parameter, outbox, suggestedOutboxName);
            }
        }
    }

    /// <summary>
    ///     Determines whether the type implements a command handler interface.
    /// </summary>
    /// <param name="type">The candidate handler type symbol.</param>
    /// <param name="commandHandler">The command handler contract symbol, when referenced.</param>
    /// <param name="commandHandlerWithResult">The command handler with result contract symbol, when referenced.</param>
    /// <returns><see langword="true" /> when the type implements a command handler interface; otherwise, <see langword="false" />.</returns>
    /// <remarks>
    ///     Only <c>ICommandHandler&lt;TCommand&gt;</c> and <c>ICommandHandler&lt;TCommand, TCommandResult&gt;</c>
    ///     count. Messaging-level handlers whose message type is a command stay out of scope.
    /// </remarks>
    private static bool IsCommandHandler(
        INamedTypeSymbol type,
        INamedTypeSymbol? commandHandler,
        INamedTypeSymbol? commandHandlerWithResult)
    {
        foreach (var candidate in type.AllInterfaces)
        {
            var definition = candidate.OriginalDefinition;

            if (commandHandler is not null &&
                SymbolEqualityComparer.Default.Equals(definition, commandHandler))
            {
                return true;
            }

            if (commandHandlerWithResult is not null &&
                SymbolEqualityComparer.Default.Equals(definition, commandHandlerWithResult))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Gets the transactional outbox type the diagnostic suggests, based on the storage the compilation resolves.
    /// </summary>
    /// <param name="cache">The shared compilation cache.</param>
    /// <returns>
    ///     <c>ITransactionalOutbox&lt;TContext&gt;</c> when the Entity Framework Core outbox storage resolves,
    ///     <c>ITransactionalOutbox</c> when the Marten or PostgreSQL outbox storage resolves, otherwise
    ///     <see langword="null" />.
    /// </returns>
    /// <remarks>
    ///     <c>ITransactionalOutbox&lt;TContext&gt;</c> itself lives in the outbox abstractions, which every outbox
    ///     application references, so its presence says nothing. Only a transactional storage package makes the
    ///     non-transactional outbox the wrong choice inside a command handler. The Entity Framework Core storage
    ///     binds the outbox row to a <c>DbContext</c>, hence the generic suggestion; Marten and PostgreSQL storage
    ///     bind it to the ambient session, hence the non-generic one. When several storages resolve, the Entity
    ///     Framework Core suggestion wins.
    /// </remarks>
    private static string? GetSuggestedTransactionalOutboxName(LiteBusCompilationCache cache)
    {
        if (cache.GetTypeByMetadataName("LiteBus.Outbox.Storage.EntityFrameworkCore.OutboxModuleBuilderEfCoreExtensions") is not null)
        {
            return "ITransactionalOutbox<TContext>";
        }

        if (cache.GetTypeByMetadataName("LiteBus.Outbox.Storage.PostgreSql.OutboxModuleBuilderPostgreSqlExtensions") is not null
            || cache.GetTypeByMetadataName("LiteBus.Outbox.Storage.Marten.PostgreSqlOutboxModuleBuilderMartenExtensions") is not null)
        {
            return "ITransactionalOutbox";
        }

        return null;
    }

    /// <summary>
    ///     Reports a diagnostic when the parameter type is the non-transactional outbox.
    /// </summary>
    /// <param name="context">The symbol analysis context.</param>
    /// <param name="handlerType">The command handler type symbol.</param>
    /// <param name="parameter">The constructor parameter symbol.</param>
    /// <param name="outbox">The non-transactional outbox interface symbol.</param>
    /// <param name="suggestedOutboxName">The transactional outbox type name the message suggests.</param>
    private static void ReportIfNonTransactionalOutbox(
        SymbolAnalysisContext context,
        INamedTypeSymbol handlerType,
        IParameterSymbol parameter,
        INamedTypeSymbol outbox,
        string suggestedOutboxName)
    {
        if (!IsOutboxType(parameter.Type, outbox))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.NonTransactionalOutboxInCommandHandler,
            LiteBusSymbols.GetDiagnosticLocation(
                context.Compilation,
                parameter.Locations.FirstOrDefault() ?? Location.None),
            handlerType.Name,
            suggestedOutboxName));
    }

    /// <summary>
    ///     Determines whether the parameter type is the outbox type or implements it.
    /// </summary>
    /// <param name="parameterType">The parameter type symbol.</param>
    /// <param name="outbox">The non-transactional outbox interface symbol.</param>
    /// <returns><see langword="true" /> when the parameter type is the outbox; otherwise, <see langword="false" />.</returns>
    private static bool IsOutboxType(ITypeSymbol parameterType, INamedTypeSymbol outbox)
    {
        if (SymbolEqualityComparer.Default.Equals(parameterType.OriginalDefinition, outbox))
        {
            return true;
        }

        foreach (var candidate in parameterType.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, outbox))
            {
                return true;
            }
        }

        return false;
    }
}
