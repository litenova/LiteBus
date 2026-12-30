using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Gathers durable contract registrations from invocation nodes for one compilation.
/// </summary>
/// <remarks>
///     One instance serves one compilation. Syntax node actions feed invocations through <see cref="AddInvocation" />,
///     which rejects invocations whose name cannot register contracts from syntax alone and binds only the rest.
///     <see cref="ToRegisteredTypes" /> and <see cref="ToRegisteredAssemblies" /> run at compilation end.
/// </remarks>
internal sealed class ContractRegistrationCollector
{
    private readonly INamedTypeSymbol? _contractWriter;

    private readonly INamedTypeSymbol? _contractRegistry;

    private readonly INamedTypeSymbol? _contractBuilder;

    private readonly INamedTypeSymbol? _commandModuleBuilder;

    private readonly INamedTypeSymbol? _eventModuleBuilder;

    private readonly INamedTypeSymbol? _queryModuleBuilder;

    private readonly INamedTypeSymbol? _systemType;

    private readonly INamedTypeSymbol? _systemReflectionAssembly;

    private readonly ConcurrentDictionary<ITypeSymbol, byte> _registeredTypes = new(SymbolEqualityComparer.Default);

    private readonly ConcurrentDictionary<IAssemblySymbol, byte> _registeredAssemblies = new(SymbolEqualityComparer.Default);

    internal ContractRegistrationCollector(LiteBusKnownSymbols symbols)
    {
        if (symbols is null)
        {
            throw new ArgumentNullException(nameof(symbols));
        }

        _contractWriter = symbols.IContractWriter;
        _contractRegistry = symbols.IMessageContractRegistry;
        _contractBuilder = symbols.MessageContractBuilder;
        _commandModuleBuilder = symbols.CommandModuleBuilder;
        _eventModuleBuilder = symbols.EventModuleBuilder;
        _queryModuleBuilder = symbols.QueryModuleBuilder;
        _systemType = symbols.SystemType;
        _systemReflectionAssembly = symbols.SystemReflectionAssembly;
    }

    internal void AddInvocation(SemanticModel semanticModel, InvocationExpressionSyntax invocation, CancellationToken cancellationToken)
    {
        var name = GetInvokedName(invocation.Expression);

        if (name == "Register")
        {
            AddRegisteredType(semanticModel, invocation, cancellationToken);
        }
        else if (name == "RegisterFromAssembly" || name == "AddFromAssembly")
        {
            AddRegisteredAssembly(semanticModel, invocation, cancellationToken);
        }
    }

    /// <summary>
    ///     Determines whether one invocation registers contracts for one message type.
    /// </summary>
    /// <param name="semanticModel">The semantic model for the invocation.</param>
    /// <param name="invocation">The invocation node.</param>
    /// <param name="messageType">The registered message type symbol to compare against.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true" /> when the invocation is a contract registration for <paramref name="messageType" />.</returns>
    /// <remarks>
    ///     The check is stateless: it binds only this invocation and records nothing, so concurrent syntax actions
    ///     can share one collector without contending on the gathered registrations. Only <c>Register</c> on a
    ///     contract writer surface counts, through the same receiver matching as <see cref="AddInvocation" />.
    /// </remarks>
    internal bool IsRegisterInvocationForType(
        SemanticModel semanticModel,
        InvocationExpressionSyntax invocation,
        ITypeSymbol messageType,
        CancellationToken cancellationToken)
    {
        if (semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method ||
            !IsContractRegisterMethod(method))
        {
            return false;
        }

        if (method.TypeArguments.Length > 0)
        {
            return SymbolEqualityComparer.Default.Equals(method.TypeArguments[0], messageType);
        }

        if (invocation.ArgumentList.Arguments.Count == 0)
        {
            return false;
        }

        var typeArgument = ResolveTypeArgument(
            invocation.ArgumentList.Arguments[0].Expression,
            semanticModel,
            cancellationToken);

        return typeArgument is not null &&
               SymbolEqualityComparer.Default.Equals(typeArgument, messageType);
    }

    internal ImmutableHashSet<ITypeSymbol> ToRegisteredTypes()
    {
        var builder = ImmutableHashSet.CreateBuilder<ITypeSymbol>(SymbolEqualityComparer.Default);

        foreach (var type in _registeredTypes.Keys)
        {
            builder.Add(type);
        }

        return builder.ToImmutable();
    }

    internal ImmutableHashSet<IAssemblySymbol> ToRegisteredAssemblies()
    {
        var builder = ImmutableHashSet.CreateBuilder<IAssemblySymbol>(SymbolEqualityComparer.Default);

        foreach (var assembly in _registeredAssemblies.Keys)
        {
            builder.Add(assembly);
        }

        return builder.ToImmutable();
    }

    private static string? GetInvokedName(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess.Name.Identifier.Text,
            MemberBindingExpressionSyntax memberBinding => memberBinding.Name.Identifier.Text,
            IdentifierNameSyntax identifier => identifier.Identifier.Text,
            _ => null
        };
    }

    /// <summary>
    ///     Adds the message type registered by one <c>Register</c> invocation, when it registers contracts.
    /// </summary>
    /// <param name="semanticModel">The semantic model for the invocation.</param>
    /// <param name="invocation">The invocation node.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <remarks>
    ///     Only <c>Register</c> on a contract writer surface counts. <c>Register</c> on any other type, including the
    ///     message, command, event, and query module builders, only records handler and message types and never
    ///     satisfies durable contract registration.
    /// </remarks>
    private void AddRegisteredType(SemanticModel semanticModel, InvocationExpressionSyntax invocation, CancellationToken cancellationToken)
    {
        if (semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method ||
            !IsContractRegisterMethod(method))
        {
            return;
        }

        if (method.TypeArguments.Length > 0)
        {
            _registeredTypes.TryAdd(method.TypeArguments[0], 0);
            return;
        }

        if (invocation.ArgumentList.Arguments.Count == 0)
        {
            return;
        }

        var typeArgument = ResolveTypeArgument(
            invocation.ArgumentList.Arguments[0].Expression,
            semanticModel,
            cancellationToken);

        if (typeArgument is not null)
        {
            _registeredTypes.TryAdd(typeArgument, 0);
        }
    }

    /// <summary>
    ///     Adds the assembly registered by one assembly scan invocation, when it scans contracts.
    /// </summary>
    /// <param name="semanticModel">The semantic model for the invocation.</param>
    /// <param name="invocation">The invocation node.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <remarks>
    ///     Every assembly scan counts except the axis builder scans (<c>CommandModuleBuilder</c>,
    ///     <c>EventModuleBuilder</c>, and <c>QueryModuleBuilder</c>), which only record message types.
    ///     <c>MessageModuleBuilder.RegisterFromAssembly</c> applies scanned contracts and counts.
    /// </remarks>
    private void AddRegisteredAssembly(SemanticModel semanticModel, InvocationExpressionSyntax invocation, CancellationToken cancellationToken)
    {
        if (semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method ||
            !IsContractRegisterFromAssemblyMethod(method))
        {
            return;
        }

        if (invocation.ArgumentList.Arguments.Count == 0)
        {
            return;
        }

        var assemblyArgument = invocation.ArgumentList.Arguments[0].Expression;
        var assemblySymbol = ResolveAssemblyArgument(assemblyArgument, semanticModel, cancellationToken);

        if (assemblySymbol is not null)
        {
            _registeredAssemblies.TryAdd(assemblySymbol, 0);
        }
    }

    private static ITypeSymbol? ResolveTypeArgument(
        ExpressionSyntax expression,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        if (expression is TypeOfExpressionSyntax typeOfExpression)
        {
            return semanticModel.GetTypeInfo(typeOfExpression.Type, cancellationToken).Type;
        }

        return semanticModel.GetTypeInfo(expression, cancellationToken).Type;
    }

    /// <summary>
    ///     Resolves the assembly argument from a registration expression.
    /// </summary>
    /// <param name="expression">The assembly argument expression.</param>
    /// <param name="semanticModel">The semantic model.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The resolved assembly symbol, if any.</returns>
    /// <remarks>
    ///     <c>typeof(T)</c> and <c>typeof(T).Assembly</c> forms resolve, including through a local initialized to
    ///     either form, as do <c>Assembly.GetExecutingAssembly()</c> and <c>Assembly.GetCallingAssembly()</c>, which
    ///     answer the containing assembly. Assembly instances observed at analysis time are never read from disk.
    /// </remarks>
    private IAssemblySymbol? ResolveAssemblyArgument(
        ExpressionSyntax expression,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        var visited = new HashSet<SyntaxNode>();
        var current = expression;

        while (current is not null && visited.Add(current))
        {
            if (current is TypeOfExpressionSyntax typeOfExpression)
            {
                var type = semanticModel.GetTypeInfo(typeOfExpression.Type, cancellationToken).Type;

                return type?.ContainingAssembly;
            }

            if (current is MemberAccessExpressionSyntax memberAccess &&
                memberAccess.Name.Identifier.Text == "Assembly" &&
                memberAccess.Expression is TypeOfExpressionSyntax nestedTypeOf)
            {
                var type = semanticModel.GetTypeInfo(nestedTypeOf.Type, cancellationToken).Type;

                return type?.ContainingAssembly;
            }

            if (current is InvocationExpressionSyntax assemblyCall &&
                IsExecutingOrCallingAssemblyCall(assemblyCall, semanticModel, cancellationToken))
            {
                return semanticModel.Compilation.Assembly;
            }

            if (current is IdentifierNameSyntax identifier &&
                FollowLocalAssemblyInitializer(identifier, semanticModel, cancellationToken) is { } initializer)
            {
                current = initializer;
                continue;
            }

            return null;
        }

        return null;
    }

    private bool IsExecutingOrCallingAssemblyCall(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        if (invocation.ArgumentList.Arguments.Count != 0)
        {
            return false;
        }

        if (semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method)
        {
            return false;
        }

        if (method.Name is not ("GetExecutingAssembly" or "GetCallingAssembly"))
        {
            return false;
        }

        return _systemReflectionAssembly is not null &&
               method.ContainingType is not null &&
               SymbolEqualityComparer.Default.Equals(method.ContainingType.OriginalDefinition, _systemReflectionAssembly);
    }

    private static ExpressionSyntax? FollowLocalAssemblyInitializer(
        IdentifierNameSyntax identifier,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        if (semanticModel.GetSymbolInfo(identifier, cancellationToken).Symbol is not ILocalSymbol local)
        {
            return null;
        }

        foreach (var reference in local.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax(cancellationToken) is VariableDeclaratorSyntax
                {
                    Initializer.Value: { } initializer
                })
            {
                return initializer;
            }
        }

        return null;
    }

    /// <summary>
    ///     Determines whether the method registers a durable contract type.
    /// </summary>
    /// <param name="method">The invoked method symbol.</param>
    /// <returns><see langword="true" /> when the method registers a contract.</returns>
    /// <remarks>
    ///     <c>Register</c> on a contract writer surface always counts, including extension methods whose receiver is
    ///     a writer surface. <c>Register</c> on any other type never counts, even when that type also offers an
    ///     assembly scan: a same-shaped handler registry or test double records something else.
    /// </remarks>
    private bool IsContractRegisterMethod(IMethodSymbol method)
    {
        if (method.Name != "Register" || method.ContainingType is null)
        {
            return false;
        }

        if (!HasContractRegisterSignature(method))
        {
            return false;
        }

        if (IsContractWriterType(method.ContainingType))
        {
            return true;
        }

        return IsContractWriterExtension(method);
    }

    private bool HasContractRegisterSignature(IMethodSymbol method)
    {
        if (method.TypeArguments.Length > 0)
        {
            return true;
        }

        var firstParameter = method.Parameters.FirstOrDefault();

        return _systemType is not null &&
               firstParameter is not null &&
               firstParameter.Type is INamedTypeSymbol firstParameterType &&
               SymbolEqualityComparer.Default.Equals(firstParameterType.OriginalDefinition, _systemType);
    }

    /// <summary>
    ///     Determines whether the method is an extension method whose receiver is a durable contract writer surface.
    /// </summary>
    /// <param name="method">The invoked method symbol.</param>
    /// <returns><see langword="true" /> when the extension receiver is a contract writer surface.</returns>
    /// <remarks>
    ///     <see cref="IMethodSymbol.ReducedFrom" /> carries the original signature including the <c>this</c>
    ///     parameter, while the reduced symbol drops it, so the original is preferred the same way module builder
    ///     detection prefers it.
    /// </remarks>
    private bool IsContractWriterExtension(IMethodSymbol method)
    {
        var declaredMethod = method.ReducedFrom ?? method;

        if (declaredMethod is not { IsExtensionMethod: true, Parameters.Length: > 0 })
        {
            return false;
        }

        return declaredMethod.Parameters[0].Type is INamedTypeSymbol receiver && IsContractWriterType(receiver);
    }

    private bool IsContractWriterType(INamedTypeSymbol containingType)
    {
        if (MatchesTypeDefinition(containingType, _contractWriter) ||
            MatchesTypeDefinition(containingType, _contractRegistry) ||
            MatchesTypeDefinition(containingType, _contractBuilder))
        {
            return true;
        }

        foreach (var interfaceType in containingType.AllInterfaces)
        {
            if (MatchesTypeDefinition(interfaceType, _contractWriter) ||
                MatchesTypeDefinition(interfaceType, _contractRegistry))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesTypeDefinition(INamedTypeSymbol candidate, INamedTypeSymbol? expected)
    {
        if (expected is null)
        {
            return false;
        }

        return SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, expected);
    }

    /// <summary>
    ///     Determines whether the method registers contracts from an assembly scan.
    /// </summary>
    /// <param name="method">The invoked method symbol.</param>
    /// <returns><see langword="true" /> when the method scans an assembly.</returns>
    /// <remarks>
    ///     <c>AddFromAssembly</c> counts on contract writer surfaces. <c>RegisterFromAssembly</c> counts on every
    ///     surface, including <c>MessageModuleBuilder</c> and the <c>IContractWriter</c> scan extension, except the
    ///     axis builders (<c>CommandModuleBuilder</c>, <c>EventModuleBuilder</c>, and <c>QueryModuleBuilder</c>),
    ///     whose scans only record message types.
    /// </remarks>
    private bool IsContractRegisterFromAssemblyMethod(IMethodSymbol method)
    {
        if (method.ContainingType is null)
        {
            return false;
        }

        if (method.Name == "AddFromAssembly")
        {
            return IsContractWriterType(method.ContainingType);
        }

        if (method.Name != "RegisterFromAssembly")
        {
            return false;
        }

        return !MatchesTypeDefinition(method.ContainingType, _commandModuleBuilder) &&
               !MatchesTypeDefinition(method.ContainingType, _eventModuleBuilder) &&
               !MatchesTypeDefinition(method.ContainingType, _queryModuleBuilder);
    }
}
