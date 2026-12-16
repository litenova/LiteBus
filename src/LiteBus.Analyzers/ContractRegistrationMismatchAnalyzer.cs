using System;
using System.Collections.Immutable;
using LiteBus.Analyzers.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace LiteBus.Analyzers;

/// <summary>
///     Reports a contract registration whose name or version differs from the registered type's
///     <c>[MessageContract]</c> attribute.
/// </summary>
/// <remarks>
///     An explicit registration and the attribute must describe the same contract. The runtime rejects a disagreement
///     with <c>MessageContractMismatchException</c> while the host composes, so this rule reports the call and makes
///     the mistake visible at build time. It is a per-call check and needs no compilation-end action.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ContractRegistrationMismatchAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    ///     The contract version used when <c>[MessageContract]</c> or <c>Register</c> omits the version argument.
    /// </summary>
    private const int DefaultVersion = 1;

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [DiagnosticDescriptors.ContractRegistrationMismatch];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(RegisterContractAnalysis);
    }

    /// <summary>
    ///     Registers the per-invocation analysis when the compilation references a contract writer surface and the
    ///     <c>[MessageContract]</c> attribute.
    /// </summary>
    /// <param name="context">The compilation start analysis context.</param>
    private static void RegisterContractAnalysis(CompilationStartAnalysisContext context)
    {
        var symbols = LiteBusCompilationCache.Get(context.Compilation).Symbols;

        if (symbols.MessageContractAttribute is null ||
            (symbols.IContractWriter is null &&
             symbols.IMessageContractRegistry is null &&
             symbols.MessageContractBuilder is null))
        {
            return;
        }

        var contracts = new ContractRegistrationCollector(symbols);

        context.RegisterSyntaxNodeAction(
            nodeContext => AnalyzeInvocation(nodeContext, contracts, symbols),
            SyntaxKind.InvocationExpression);
    }

    /// <summary>
    ///     Reports one contract registration whose constant name or version differs from the registered type's
    ///     <c>[MessageContract]</c> attribute.
    /// </summary>
    /// <param name="context">The syntax node analysis context.</param>
    /// <param name="contracts">The contract registration collector built from the cached symbols.</param>
    /// <param name="symbols">The per-compilation cached symbols shared by every analyzer.</param>
    /// <remarks>
    ///     The receiver is matched by <see cref="ContractRegistrationCollector" />, the helper the explicit
    ///     registration rule uses, so only contract writer surfaces are checked. A type argument that is not a named
    ///     type, a type without the attribute, and non-constant name or version arguments are skipped.
    /// </remarks>
    private static void AnalyzeInvocation(
        SyntaxNodeAnalysisContext context,
        ContractRegistrationCollector contracts,
        LiteBusKnownSymbols symbols)
    {
        var invocation = (InvocationExpressionSyntax) context.Node;

        if (ModuleConfigurationAnalysis.GetInvokedMethodName(invocation) != "Register")
        {
            return;
        }

        if (context.SemanticModel.GetOperation(invocation, context.CancellationToken) is not IInvocationOperation operation ||
            operation.TargetMethod.Name != "Register" ||
            operation.TargetMethod.TypeArguments.Length == 0 ||
            operation.TargetMethod.TypeArguments[0] is not INamedTypeSymbol messageType)
        {
            return;
        }

        if (!contracts.IsRegisterInvocationForType(
                context.SemanticModel,
                invocation,
                messageType,
                context.CancellationToken))
        {
            return;
        }

        if (!TryReadRegistrationArguments(operation, out var name, out var version) ||
            !TryReadDeclaredContract(messageType, symbols.MessageContractAttribute, out var declaredName, out var declaredVersion))
        {
            return;
        }

        if (string.Equals(name, declaredName, StringComparison.Ordinal) && version == declaredVersion)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.ContractRegistrationMismatch,
            invocation.GetLocation(),
            ContractRegistrationAnalysis.GetClosedRegistrationTypeDisplay(messageType),
            name,
            version,
            declaredName,
            declaredVersion));
    }

    /// <summary>
    ///     Reads the constant name and version arguments of a contract registration.
    /// </summary>
    /// <param name="operation">The invocation operation.</param>
    /// <param name="name">The registration name when the method returns <see langword="true" />.</param>
    /// <param name="version">The registration version when the method returns <see langword="true" />.</param>
    /// <returns><see langword="true" /> when both values are compile-time constants.</returns>
    /// <remarks>
    ///     Arguments are matched to parameters by name, so named arguments in a different order resolve as well. An
    ///     omitted version keeps <see cref="DefaultVersion" />, which is also how Roslyn binds the optional parameter.
    /// </remarks>
    private static bool TryReadRegistrationArguments(IInvocationOperation operation, out string name, out int version)
    {
        name = string.Empty;
        version = DefaultVersion;
        var hasName = false;

        foreach (var argument in operation.Arguments)
        {
            switch (argument.Parameter?.Name)
            {
                case "name":
                    if (argument.Value.ConstantValue.HasValue && argument.Value.ConstantValue.Value is string nameValue)
                    {
                        name = nameValue;
                        hasName = true;
                    }
                    else
                    {
                        return false;
                    }

                    break;
                case "version":
                    if (argument.Value.ConstantValue.HasValue && argument.Value.ConstantValue.Value is int versionValue)
                    {
                        version = versionValue;
                    }
                    else if (argument.ArgumentKind == ArgumentKind.DefaultValue &&
                             argument.Parameter?.ExplicitDefaultValue is int defaultVersion)
                    {
                        version = defaultVersion;
                    }
                    else
                    {
                        return false;
                    }

                    break;
            }
        }

        return hasName;
    }

    /// <summary>
    ///     Reads the name and version declared by the message type's <c>[MessageContract]</c> attribute.
    /// </summary>
    /// <param name="messageType">The registered message type symbol.</param>
    /// <param name="messageContractAttribute">The cached <c>[MessageContract]</c> attribute symbol.</param>
    /// <param name="name">The declared contract name when the method returns <see langword="true" />.</param>
    /// <param name="version">The declared contract version when the method returns <see langword="true" />.</param>
    /// <returns><see langword="true" /> when the type carries the attribute.</returns>
    private static bool TryReadDeclaredContract(
        INamedTypeSymbol messageType,
        INamedTypeSymbol? messageContractAttribute,
        out string name,
        out int version)
    {
        name = string.Empty;
        version = DefaultVersion;

        if (messageContractAttribute is null)
        {
            return false;
        }

        foreach (var attribute in messageType.GetAttributes())
        {
            var attributeClass = attribute.AttributeClass;

            if (attributeClass is null ||
                !SymbolEqualityComparer.Default.Equals(attributeClass.OriginalDefinition, messageContractAttribute))
            {
                continue;
            }

            if (attribute.ConstructorArguments.Length == 0 ||
                attribute.ConstructorArguments[0].Value is not string declaredName)
            {
                return false;
            }

            name = declaredName;
            version = attribute.ConstructorArguments.Length > 1 &&
                      attribute.ConstructorArguments[1].Value is int declaredVersion
                ? declaredVersion
                : DefaultVersion;
            return true;
        }

        return false;
    }
}
