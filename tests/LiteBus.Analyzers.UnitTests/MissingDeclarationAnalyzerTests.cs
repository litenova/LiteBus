using LiteBus.Auditing.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;

namespace LiteBus.Analyzers.UnitTests;

/// <summary>
///     Tests for the <see cref="MissingDeclarationAnalyzer" /> rule, the general form of LB1018.
/// </summary>
public sealed class MissingDeclarationAnalyzerTests
{
    /// <summary>
    ///     An <c>.editorconfig</c> requiring the application's own declaration.
    /// </summary>
    private const string RequirePermission = """
                                             is_global = true
                                             litebus_required_declarations = App.RequiredPermission
                                             """;

    /// <summary>
    ///     An <c>.editorconfig</c> naming a declaration type that does not resolve.
    /// </summary>
    private const string UnresolvableName = """
                                            is_global = true
                                            litebus_required_declarations = App.TypoedPermision
                                            """;

    /// <summary>
    ///     The using directives every case shares, kept first so appended source stays compilable.
    /// </summary>
    private const string Header = """
                                  using App;
                                  using LiteBus.Commands.Abstractions;
                                  using LiteBus.Messaging.Abstractions;
                                  using LiteBus.Auditing.Abstractions;
                                  using LiteBus.Queries.Abstractions;

                                  """;

    /// <summary>
    ///     The application-side declaration types every case shares, appended after the message types.
    /// </summary>
    private const string Declarations = """

                                        namespace App
                                        {
                                            public sealed record RequiredPermission(string Name);

                                            [MessageDeclaration(typeof(RequiredPermission))]
                                            [System.AttributeUsage(System.AttributeTargets.Class, Inherited = false)]
                                            public sealed class RequiresPermissionAttribute : System.Attribute, IMessageDeclarationSource
                                            {
                                                public RequiresPermissionAttribute(string permission) => Permission = permission;

                                                public string Permission { get; }

                                                public System.Type DeclarationType => typeof(RequiredPermission);

                                                public object CreateDeclaration() => new RequiredPermission(Permission);
                                            }
                                        }
                                        """;

    /// <summary>
    ///     Builds a full compilation from the shared header, the case's message types, and the shared declarations.
    /// </summary>
    /// <param name="body">The message and definition types under test.</param>
    /// <returns>The source to analyze.</returns>
    private static string Source(string body)
    {
        return Header + body + Declarations;
    }

    /// <summary>
    ///     Verifies that no configuration means no diagnostics, so the rule is inert until asked for.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task WithoutConfiguration_ProducesNoDiagnostic()
    {
        var source = Source("public sealed record CreateUserCommand(string Name) : ICommand;");

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MissingDeclarationAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a command declaring the required value through an annotated attribute passes.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task AttributeDeclaredCommand_ProducesNoDiagnostic()
    {
        var source = Source("""
                            [RequiresPermission("users.create")]
                            public sealed record CreateUserCommand(string Name) : ICommand;
                            """);

        return AnalyzerTest.VerifyWithEditorConfigAsync<MissingDeclarationAnalyzer>(source, RequirePermission);
    }

    /// <summary>
    ///     Verifies that a definition class declaring the required value passes.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task DefinitionDeclaredCommand_ProducesNoDiagnostic()
    {
        var source = Source("""
                            public sealed record ShipOrderCommand : ICommand;

                            public sealed class ShipOrderCommandDefinition
                                : IMessageDefinition<ShipOrderCommand, RequiredPermission>
                            {
                                public RequiredPermission Value => new("orders.ship");
                            }
                            """);

        return AnalyzerTest.VerifyWithEditorConfigAsync<MissingDeclarationAnalyzer>(source, RequirePermission);
    }

    /// <summary>
    ///     Verifies that a definition declaring the required value through <c>Describe</c> passes.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    /// <remarks>
    ///     The general form of the LB1018 gap: the keyed contract names its value type, so the rule could read it off
    ///     the interface, and the <c>Describe</c> shape names nothing, so the rule has to read the body. Both
    ///     analyzers share the collection pass, so both were blind to the shape the documentation recommends.
    /// </remarks>
    [Fact]
    public Task DescribeDeclaredCommand_ProducesNoDiagnostic()
    {
        var source = Source("""
                            public sealed record ShipOrderCommand : ICommand;

                            public sealed class ShipOrderCommandDefinition : IMessageDefinition<ShipOrderCommand>
                            {
                                public void Describe(IMessageDeclarations declarations)
                                {
                                    declarations.Declare(new RequiredPermission("orders.ship"));
                                }
                            }
                            """);

        return AnalyzerTest.VerifyWithEditorConfigAsync<MissingDeclarationAnalyzer>(source, RequirePermission);
    }

    /// <summary>
    ///     Verifies that declaring the message exempt through <c>Describe</c> passes.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    /// <remarks>
    ///     <c>Exempt</c> states that a message deliberately has no value for the requirement, which answers the rule
    ///     exactly as <c>[DeclarationExempt]</c> does.
    /// </remarks>
    [Fact]
    public Task DescribeExemptedCommand_ProducesNoDiagnostic()
    {
        var source = Source("""
                            public sealed record PingCommand : ICommand;

                            public sealed class PingCommandDefinition : IMessageDefinition<PingCommand>
                            {
                                public void Describe(IMessageDeclarations declarations)
                                {
                                    declarations.Exempt<RequiredPermission>("a liveness probe needs no permission");
                                }
                            }
                            """);

        return AnalyzerTest.VerifyWithEditorConfigAsync<MissingDeclarationAnalyzer>(source, RequirePermission);
    }

    /// <summary>
    ///     Verifies that a declaration written for a marker interface covers the messages beneath it.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task DeclarationOnAMarkerInterface_CoversTheFamily()
    {
        var source = Source("""
                            public interface IPublicCommand;

                            public sealed record PingCommand : ICommand, IPublicCommand;

                            public sealed class PublicCommandDefinition
                                : IMessageDefinition<IPublicCommand, RequiredPermission>
                            {
                                public RequiredPermission Value => new("public");
                            }
                            """);

        return AnalyzerTest.VerifyWithEditorConfigAsync<MissingDeclarationAnalyzer>(source, RequirePermission);
    }

    /// <summary>
    ///     Verifies that a recorded exemption satisfies the requirement.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ExemptCommand_ProducesNoDiagnostic()
    {
        var source = Source("""
                            [DeclarationExempt(typeof(RequiredPermission), "the storefront is public")]
                            public sealed record BrowseStorefrontCommand : ICommand;
                            """);

        return AnalyzerTest.VerifyWithEditorConfigAsync<MissingDeclarationAnalyzer>(source, RequirePermission);
    }

    /// <summary>
    ///     Verifies that an exemption for a different value type does not satisfy this requirement.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ExemptionForAnotherValue_StillProducesDiagnostic()
    {
        var source = Source("""
                            [DeclarationExempt(typeof(AuditDeclaration), "not a sensitive action")]
                            public sealed record {|#0:BrowseStorefrontCommand|} : ICommand; public sealed class BrowseStorefrontCommandHandler : LiteBus.Commands.Abstractions.ICommandHandler<BrowseStorefrontCommand> { public System.Threading.Tasks.Task HandleAsync(BrowseStorefrontCommand command, System.Threading.CancellationToken cancellationToken = default) => System.Threading.Tasks.Task.CompletedTask; }
                            """);

        return AnalyzerTest.VerifyWithEditorConfigAsync<MissingDeclarationAnalyzer>(
            source,
            RequirePermission,
            (DiagnosticDescriptors.MissingDeclaration, 0, ["BrowseStorefrontCommand", "RequiredPermission"]));
    }

    /// <summary>
    ///     Verifies that a command stating no position produces LB1020 naming the message and the value type.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task UndeclaredCommand_ProducesDiagnostic()
    {
        var source = Source("public sealed record {|#0:CreateUserCommand|}(string Name) : ICommand; public sealed class CreateUserCommandHandler : LiteBus.Commands.Abstractions.ICommandHandler<CreateUserCommand> { public System.Threading.Tasks.Task HandleAsync(CreateUserCommand command, System.Threading.CancellationToken cancellationToken = default) => System.Threading.Tasks.Task.CompletedTask; }");

        return AnalyzerTest.VerifyWithEditorConfigAsync<MissingDeclarationAnalyzer>(
            source,
            RequirePermission,
            (DiagnosticDescriptors.MissingDeclaration, 0, ["CreateUserCommand", "RequiredPermission"]));
    }

    /// <summary>
    ///     Verifies that a query is held to the same requirement as a command.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task UndeclaredQuery_ProducesDiagnostic()
    {
        var source = Source("public sealed record {|#0:ReadUserQuery|} : IQuery<string>; public sealed class ReadUserQueryHandler : LiteBus.Queries.Abstractions.IQueryHandler<ReadUserQuery, string> { public System.Threading.Tasks.Task<string> HandleAsync(ReadUserQuery query, System.Threading.CancellationToken cancellationToken = default) => System.Threading.Tasks.Task.FromResult<string>(default!); }");

        return AnalyzerTest.VerifyWithEditorConfigAsync<MissingDeclarationAnalyzer>(
            source,
            RequirePermission,
            (DiagnosticDescriptors.MissingDeclaration, 0, ["ReadUserQuery", "RequiredPermission"]));
    }

    /// <summary>
    ///     Verifies that a name which does not resolve is reported rather than silently disabling the requirement.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task UnresolvableRequiredType_ProducesConfigurationDiagnostic()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              """;

        return AnalyzerTest.VerifyUnlocatedWithEditorConfigAsync<MissingDeclarationAnalyzer>(
            source,
            UnresolvableName,
            DiagnosticDescriptors.UnresolvedRequiredDeclaration,
            "App.TypoedPermision");
    }

    /// <summary>
    ///     Verifies that an unresolvable configured name is reported in a compilation that references the message
    ///     contracts, using the same name as the case without those references.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task UnresolvableRequiredTypeWithMessageMarkers_ProducesConfigurationDiagnostic()
    {
        const string source = """
                              using LiteBus.Queries.Abstractions;

                              public sealed record ReadUserQuery : IQuery<string>;
                              """;

        return AnalyzerTest.VerifyUnlocatedWithEditorConfigAsync<MissingDeclarationAnalyzer>(
            source,
            UnresolvableName,
            DiagnosticDescriptors.UnresolvedRequiredDeclaration,
            "App.TypoedPermision");
    }

    /// <summary>
    ///     Verifies that an unresolvable configured name is not reported in a compilation that references no LiteBus
    ///     message contracts and declares no messages.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task UnresolvableRequiredTypeWithoutMessageMarkers_ProducesNoDiagnostic()
    {
        const string source = """
                              namespace App;

                              public sealed record DomainType(string Name);
                              """;

        return VerifyWithoutMessageMarkersAsync(source, UnresolvableName);
    }

    /// <summary>
    ///     Verifies that a definition <c>Describe</c> and a catalog <c>Describe</c> in one compilation both cover
    ///     their handled commands.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    /// <remarks>
    ///     Both shapes register on the same method declaration kind through one callback. Each command carries a
    ///     handler so the compilation judges it: dispatching to only one reader reports the other command, so this
    ///     case fails if the merged callback drops a branch.
    /// </remarks>
    [Fact]
    public Task DefinitionAndCatalogDescribe_BothCoverHandledCommands()
    {
        var source = Source("""
                            public sealed record ShipOrderCommand : ICommand; public sealed class ShipOrderCommandHandler : LiteBus.Commands.Abstractions.ICommandHandler<ShipOrderCommand> { public System.Threading.Tasks.Task HandleAsync(ShipOrderCommand command, System.Threading.CancellationToken cancellationToken = default) => System.Threading.Tasks.Task.CompletedTask; }

                            public sealed class ShipOrderCommandDefinition : IMessageDefinition<ShipOrderCommand>
                            {
                                public void Describe(IMessageDeclarations declarations)
                                {
                                    declarations.Declare(new RequiredPermission("orders.ship"));
                                }
                            }

                            public sealed record RefundCommand : ICommand; public sealed class RefundCommandHandler : LiteBus.Commands.Abstractions.ICommandHandler<RefundCommand> { public System.Threading.Tasks.Task HandleAsync(RefundCommand command, System.Threading.CancellationToken cancellationToken = default) => System.Threading.Tasks.Task.CompletedTask; }

                            public sealed class BillingDeclarations : IMultiMessageDefinition
                            {
                                public void Describe(IMessageDeclarationCatalog catalog)
                                {
                                    catalog.Describe<RefundCommand>(declarations => declarations.Declare(new RequiredPermission("billing.refund")));
                                }
                            }
                            """);

        return AnalyzerTest.VerifyWithEditorConfigAsync<MissingDeclarationAnalyzer>(source, RequirePermission);
    }

    /// <summary>
    ///     Verifies that one undeclared handled command beside commands declared through both <c>Describe</c>
    ///     shapes reports exactly once.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task UndeclaredCommandBesideDescribedCommands_ProducesOneDiagnostic()
    {
        var source = Source("""
                            public sealed record ShipOrderCommand : ICommand; public sealed class ShipOrderCommandHandler : LiteBus.Commands.Abstractions.ICommandHandler<ShipOrderCommand> { public System.Threading.Tasks.Task HandleAsync(ShipOrderCommand command, System.Threading.CancellationToken cancellationToken = default) => System.Threading.Tasks.Task.CompletedTask; }

                            public sealed class ShipOrderCommandDefinition : IMessageDefinition<ShipOrderCommand>
                            {
                                public void Describe(IMessageDeclarations declarations)
                                {
                                    declarations.Declare(new RequiredPermission("orders.ship"));
                                }
                            }

                            public sealed record RefundCommand : ICommand; public sealed class RefundCommandHandler : LiteBus.Commands.Abstractions.ICommandHandler<RefundCommand> { public System.Threading.Tasks.Task HandleAsync(RefundCommand command, System.Threading.CancellationToken cancellationToken = default) => System.Threading.Tasks.Task.CompletedTask; }

                            public sealed class BillingDeclarations : IMultiMessageDefinition
                            {
                                public void Describe(IMessageDeclarationCatalog catalog)
                                {
                                    catalog.Describe<RefundCommand>(declarations => declarations.Declare(new RequiredPermission("billing.refund")));
                                }
                            }

                            public sealed record {|#0:CancelOrderCommand|} : ICommand; public sealed class CancelOrderCommandHandler : LiteBus.Commands.Abstractions.ICommandHandler<CancelOrderCommand> { public System.Threading.Tasks.Task HandleAsync(CancelOrderCommand command, System.Threading.CancellationToken cancellationToken = default) => System.Threading.Tasks.Task.CompletedTask; }
                            """);

        return AnalyzerTest.VerifyWithEditorConfigAsync<MissingDeclarationAnalyzer>(
            source,
            RequirePermission,
            (DiagnosticDescriptors.MissingDeclaration, 0, ["CancelOrderCommand", "RequiredPermission"]));
    }

    /// <summary>
    ///     Verifies that an audit position stated through a definition <c>Describe</c> and through a catalog
    ///     source both satisfy the audit rule in one compilation.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    /// <remarks>
    ///     The audit analyzer shares the merged method callback with the general declaration rule. Both covered
    ///     commands carry handlers so the compilation judges them, and the undeclared third command reports once.
    /// </remarks>
    [Fact]
    public Task AuditedThroughDefinitionAndCatalog_BothSatisfyAuditRule()
    {
        var source = Source("""
                            public sealed record ShipOrderCommand : ICommand; public sealed class ShipOrderCommandHandler : LiteBus.Commands.Abstractions.ICommandHandler<ShipOrderCommand> { public System.Threading.Tasks.Task HandleAsync(ShipOrderCommand command, System.Threading.CancellationToken cancellationToken = default) => System.Threading.Tasks.Task.CompletedTask; }

                            public sealed class ShipOrderCommandDefinition : IMessageDefinition<ShipOrderCommand>
                            {
                                public void Describe(IMessageDeclarations declarations)
                                {
                                    declarations.Audited("orders.ship-order");
                                }
                            }

                            public sealed record RefundCommand : ICommand; public sealed class RefundCommandHandler : LiteBus.Commands.Abstractions.ICommandHandler<RefundCommand> { public System.Threading.Tasks.Task HandleAsync(RefundCommand command, System.Threading.CancellationToken cancellationToken = default) => System.Threading.Tasks.Task.CompletedTask; }

                            public sealed class BillingDeclarations : IMultiMessageDefinition
                            {
                                public void Describe(IMessageDeclarationCatalog catalog)
                                {
                                    catalog.Describe<RefundCommand>(declarations => declarations.Audited("billing.refund"));
                                }
                            }

                            public sealed record {|#0:CancelOrderCommand|} : ICommand; public sealed class CancelOrderCommandHandler : LiteBus.Commands.Abstractions.ICommandHandler<CancelOrderCommand> { public System.Threading.Tasks.Task HandleAsync(CancelOrderCommand command, System.Threading.CancellationToken cancellationToken = default) => System.Threading.Tasks.Task.CompletedTask; }
                            """);

        return AnalyzerTest.VerifyDiagnosticAsync<MissingAuditDeclarationAnalyzer>(
            source,
            DiagnosticDescriptors.MissingAuditDeclaration,
            0,
            "CancelOrderCommand");
    }

    /// <summary>
    ///     Verifies that the analyzer reports nothing for source compiled without the LiteBus contract references.
    /// </summary>
    /// <param name="source">The source under test, free of LiteBus types.</param>
    /// <param name="editorConfig">The <c>.editorconfig</c> content applied to the compilation.</param>
    /// <returns>A task that completes when verification finishes.</returns>
    private static Task VerifyWithoutMessageMarkersAsync(string source, string editorConfig)
    {
        var test = new CSharpAnalyzerTest<MissingDeclarationAnalyzer, DefaultVerifier>
        {
            ReferenceAssemblies = AnalyzerTest.Net10ReferenceAssemblies
        };

        test.TestState.Sources.Add(("/0/Test0.cs", source));
        test.TestState.AnalyzerConfigFiles.Add(("/.editorconfig", editorConfig));

        return test.RunAsync(CancellationToken.None);
    }
}
