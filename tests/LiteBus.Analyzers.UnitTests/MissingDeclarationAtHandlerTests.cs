using LiteBus.Auditing.Abstractions;
using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using LiteBus.Inbox.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Abstractions;
using LiteBus.Queries.Abstractions;
using LiteBus.Transport.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;

namespace LiteBus.Analyzers.UnitTests;

/// <summary>
///     Tests that declaration rules judge each message where its handler is declared.
/// </summary>
public sealed class MissingDeclarationAtHandlerTests
{
    /// <summary>
    ///     An <c>.editorconfig</c> requiring the application's own declaration.
    /// </summary>
    private const string RequirePermission = """
                                             is_global = true
                                             litebus_required_declarations = App.RequiredPermission
                                             """;

    /// <summary>
    ///     Verifies that a referenced message with its handler and its definition in the analyzed compilation produces no LB1020.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ReferencedMessageWithHandlerAndDefinition_ProducesNoDiagnostic()
    {
        const string contractsSource = """
                                       using LiteBus.Commands.Abstractions;

                                       public sealed record ProcessPaymentCommand(int PaymentId) : ICommand;
                                       """;

        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using App;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed class ProcessPaymentCommandHandler : ICommandHandler<ProcessPaymentCommand>
                              {
                                  public Task HandleAsync(ProcessPaymentCommand command, CancellationToken cancellationToken = default)
                                      => Task.CompletedTask;
                              }

                              public sealed class ProcessPaymentCommandDefinition : IMessageDefinition<ProcessPaymentCommand, RequiredPermission>
                              {
                                  public RequiredPermission Value => new("payments.process");
                              }

                              namespace App
                              {
                                  public sealed record RequiredPermission(string Name);
                              }
                              """;

        var contractsReference = CompileContracts(contractsSource);

        return VerifyLB1020WithReferencesAsync(source, [contractsReference]);
    }

    /// <summary>
    ///     Verifies that a referenced message with its handler but no definition in the analyzed compilation produces one LB1020 at the handler.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ReferencedMessageWithHandlerButNoDefinition_ProducesDiagnosticAtHandler()
    {
        const string contractsSource = """
                                       using LiteBus.Commands.Abstractions;

                                       public sealed record ProcessPaymentCommand(int PaymentId) : ICommand;
                                       """;

        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using App;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed class {|#0:ProcessPaymentCommandHandler|} : ICommandHandler<ProcessPaymentCommand>
                              {
                                  public Task HandleAsync(ProcessPaymentCommand command, CancellationToken cancellationToken = default)
                                      => Task.CompletedTask;
                              }

                              namespace App
                              {
                                  public sealed record RequiredPermission(string Name);
                              }
                              """;

        var contractsReference = CompileContracts(contractsSource);

        return VerifyLB1020WithReferencesAsync(
            source,
            [contractsReference],
            (DiagnosticDescriptors.MissingDeclaration, 0, ["ProcessPaymentCommand", "RequiredPermission"]));
    }

    /// <summary>
    ///     Verifies that a message declared in the analyzed compilation with no handler and no definition produces no LB1020.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task DeclaredMessageWithoutHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              using App;
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;

                              namespace App
                              {
                                  public sealed record RequiredPermission(string Name);
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<MissingDeclarationAnalyzer>(source, RequirePermission);
    }

    /// <summary>
    ///     Verifies that a message and its handler in one compilation with no definition produces one LB1020 on the message.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task MessageAndHandlerWithoutDefinition_ProducesDiagnosticOnMessage()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using App;
                              using LiteBus.Commands.Abstractions;

                              public sealed record {|#0:CreateUserCommand|}(string Name) : ICommand;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  public Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                      => Task.CompletedTask;
                              }

                              namespace App
                              {
                                  public sealed record RequiredPermission(string Name);
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<MissingDeclarationAnalyzer>(
            source,
            RequirePermission,
            (DiagnosticDescriptors.MissingDeclaration, 0, ["CreateUserCommand", "RequiredPermission"]));
    }

    /// <summary>
    ///     Verifies that a referenced message with its handler and its audit definition in the analyzed compilation produces no LB1018.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ReferencedMessageWithHandlerAndAuditDefinition_ProducesNoDiagnostic()
    {
        const string contractsSource = """
                                       using LiteBus.Commands.Abstractions;

                                       public sealed record ProcessPaymentCommand(int PaymentId) : ICommand;
                                       """;

        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Auditing.Abstractions;
                              using LiteBus.Commands.Abstractions;

                              public sealed class ProcessPaymentCommandHandler : ICommandHandler<ProcessPaymentCommand>
                              {
                                  public Task HandleAsync(ProcessPaymentCommand command, CancellationToken cancellationToken = default)
                                      => Task.CompletedTask;
                              }

                              public sealed class ProcessPaymentCommandDefinition : IAuditDefinition<ProcessPaymentCommand>
                              {
                                  public AuditDeclaration Audit => AuditDeclaration.Audited("payments.process");
                              }
                              """;

        var contractsReference = CompileContracts(contractsSource);

        return VerifyAuditWithReferencesAsync(source, [contractsReference]);
    }

    /// <summary>
    ///     Verifies that a referenced message with its handler but no audit definition in the analyzed compilation produces one LB1018 at the handler.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ReferencedMessageWithHandlerButNoAuditDefinition_ProducesDiagnosticAtHandler()
    {
        const string contractsSource = """
                                       using LiteBus.Commands.Abstractions;

                                       public sealed record ProcessPaymentCommand(int PaymentId) : ICommand;
                                       """;

        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed class {|#0:ProcessPaymentCommandHandler|} : ICommandHandler<ProcessPaymentCommand>
                              {
                                  public Task HandleAsync(ProcessPaymentCommand command, CancellationToken cancellationToken = default)
                                      => Task.CompletedTask;
                              }
                              """;

        var contractsReference = CompileContracts(contractsSource);

        return VerifyAuditWithReferencesAsync(
            source,
            [contractsReference],
            (DiagnosticDescriptors.MissingAuditDeclaration, 0, ["ProcessPaymentCommand"]));
    }

    /// <summary>
    ///     Verifies that a message declared in the analyzed compilation with no handler produces no LB1018.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task DeclaredMessageWithoutHandler_ProducesNoAuditDiagnostic()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MissingAuditDeclarationAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a message and its handler in one compilation with no audit position produces one LB1018 on the message.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task MessageAndHandlerWithoutAuditPosition_ProducesDiagnosticOnMessage()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record {|#0:CreateUserCommand|}(string Name) : ICommand;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  public Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                      => Task.CompletedTask;
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<MissingAuditDeclarationAnalyzer>(
            source,
            DiagnosticDescriptors.MissingAuditDeclaration,
            0,
            "CreateUserCommand");
    }


    /// <summary>
    ///     Verifies that a referenced message whose keyed definition lives in the contracts assembly produces
    ///     no LB1020 at its handler in the analyzed compilation.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ReferencedKeyedDefinitionInContractsAssembly_ProducesNoDiagnostic()
    {
        const string contractsSource = """
                                       using App;
                                       using LiteBus.Commands.Abstractions;
                                       using LiteBus.Messaging.Abstractions;

                                       public sealed record ProcessPaymentCommand(int PaymentId) : ICommand;

                                       public sealed class ProcessPaymentCommandDefinition : IMessageDefinition<ProcessPaymentCommand, RequiredPermission>
                                       {
                                           public RequiredPermission Value => new("payments.process");
                                       }

                                       namespace App
                                       {
                                           public sealed record RequiredPermission(string Name);
                                       }
                                       """;

        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed class ProcessPaymentCommandHandler : ICommandHandler<ProcessPaymentCommand>
                              {
                                  public Task HandleAsync(ProcessPaymentCommand command, CancellationToken cancellationToken = default)
                                      => Task.CompletedTask;
                              }
                              """;

        var contractsReference = CompileContracts(contractsSource);

        return VerifyLB1020WithReferencesAsync(source, [contractsReference]);
    }

    /// <summary>
    ///     Verifies that a referenced message whose audit definition lives in the contracts assembly produces
    ///     no LB1018 at its handler in the analyzed compilation.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ReferencedAuditDefinitionInContractsAssembly_ProducesNoDiagnostic()
    {
        const string contractsSource = """
                                       using LiteBus.Auditing.Abstractions;
                                       using LiteBus.Commands.Abstractions;

                                       public sealed record ProcessPaymentCommand(int PaymentId) : ICommand;

                                       public sealed class ProcessPaymentCommandDefinition : IAuditDefinition<ProcessPaymentCommand>
                                       {
                                           public AuditDeclaration Audit => AuditDeclaration.Audited("payments.process");
                                       }
                                       """;

        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed class ProcessPaymentCommandHandler : ICommandHandler<ProcessPaymentCommand>
                              {
                                  public Task HandleAsync(ProcessPaymentCommand command, CancellationToken cancellationToken = default)
                                      => Task.CompletedTask;
                              }
                              """;

        var contractsReference = CompileContracts(contractsSource);

        return VerifyAuditWithReferencesAsync(source, [contractsReference]);
    }

    /// <summary>
    ///     Verifies that a referenced message declared by a catalog source in the contracts assembly produces
    ///     no LB1020 at its handler in the analyzed compilation.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ReferencedCatalogSourceInContractsAssembly_ProducesNoDiagnostic()
    {
        const string contractsSource = """
                                       using App;
                                       using LiteBus.Commands.Abstractions;
                                       using LiteBus.Messaging.Abstractions;

                                       public sealed record ProcessPaymentCommand(int PaymentId) : ICommand;

                                       public sealed class PaymentDeclarations : IMultiMessageDefinition
                                       {
                                           public void Describe(IMessageDeclarationCatalog catalog)
                                           {
                                               catalog.Describe<ProcessPaymentCommand>(declarations => declarations.Declare(new RequiredPermission("payments.process")));
                                           }
                                       }

                                       namespace App
                                       {
                                           public sealed record RequiredPermission(string Name);
                                       }
                                       """;

        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed class ProcessPaymentCommandHandler : ICommandHandler<ProcessPaymentCommand>
                              {
                                  public Task HandleAsync(ProcessPaymentCommand command, CancellationToken cancellationToken = default)
                                      => Task.CompletedTask;
                              }
                              """;

        var contractsReference = CompileContracts(contractsSource);

        return VerifyLB1020WithReferencesAsync(source, [contractsReference]);
    }

    /// <summary>
    ///     Verifies that a referenced message whose describing definition lives in the contracts assembly
    ///     produces no LB1020 at its handler in the analyzed compilation.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ReferencedDescribingDefinitionInContractsAssembly_ProducesNoDiagnostic()
    {
        const string contractsSource = """
                                       using App;
                                       using LiteBus.Commands.Abstractions;
                                       using LiteBus.Messaging.Abstractions;

                                       public sealed record ProcessPaymentCommand(int PaymentId) : ICommand;

                                       public sealed class ProcessPaymentCommandDefinition : IMessageDefinition<ProcessPaymentCommand>
                                       {
                                           public void Describe(IMessageDeclarations declarations)
                                           {
                                               declarations.Declare(new RequiredPermission("payments.process"));
                                           }
                                       }

                                       namespace App
                                       {
                                           public sealed record RequiredPermission(string Name);
                                       }
                                       """;

        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed class ProcessPaymentCommandHandler : ICommandHandler<ProcessPaymentCommand>
                              {
                                  public Task HandleAsync(ProcessPaymentCommand command, CancellationToken cancellationToken = default)
                                      => Task.CompletedTask;
                              }
                              """;

        var contractsReference = CompileContracts(contractsSource);

        return VerifyLB1020WithReferencesAsync(source, [contractsReference]);
    }

    /// <summary>
    ///     Verifies that a referenced keyed definition for another value type does not cover the required
    ///     declaration, so the handler still produces one LB1020.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ReferencedDefinitionForAnotherValue_ProducesDiagnosticAtHandler()
    {
        const string contractsSource = """
                                       using App;
                                       using LiteBus.Commands.Abstractions;
                                       using LiteBus.Messaging.Abstractions;

                                       public sealed record ProcessPaymentCommand(int PaymentId) : ICommand;

                                       public sealed class ProcessPaymentCommandDefinition : IMessageDefinition<ProcessPaymentCommand, OtherPermission>
                                       {
                                           public OtherPermission Value => new("payments.other");
                                       }

                                       namespace App
                                       {
                                           public sealed record RequiredPermission(string Name);

                                           public sealed record OtherPermission(string Name);
                                       }
                                       """;

        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed class {|#0:ProcessPaymentCommandHandler|} : ICommandHandler<ProcessPaymentCommand>
                              {
                                  public Task HandleAsync(ProcessPaymentCommand command, CancellationToken cancellationToken = default)
                                      => Task.CompletedTask;
                              }
                              """;

        var contractsReference = CompileContracts(contractsSource);

        return VerifyLB1020WithReferencesAsync(
            source,
            [contractsReference],
            (DiagnosticDescriptors.MissingDeclaration, 0, ["ProcessPaymentCommand", "RequiredPermission"]));
    }

    /// <summary>
    ///     Compiles contracts source into a referenced assembly for handler-scoped declaration tests.
    /// </summary>
    /// <param name="source">The contracts source to compile.</param>
    /// <returns>The metadata reference for the emitted assembly.</returns>
    private static MetadataReference CompileContracts(string source)
    {
        var referenceLocations = new[]
        {
            typeof(ICommand).Assembly.Location,
            typeof(IMessageDefinition).Assembly.Location,
            typeof(IAuditDefinition<>).Assembly.Location
        };

        var references = referenceLocations
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(location => MetadataReference.CreateFromFile(location))
            .ToArray();

        return AnalyzerTest.CompileToMetadataReference("ContractsAssembly", source, references);
    }

    /// <summary>
    ///     Verifies LB1020 diagnostics for source compiled with additional metadata references and the required declaration configured.
    /// </summary>
    /// <param name="source">The source under test.</param>
    /// <param name="references">Additional metadata references for the compilation.</param>
    /// <param name="expectedDiagnostics">The expected diagnostics, empty when the compilation must be clean.</param>
    /// <returns>A task that completes when verification finishes.</returns>
    private static Task VerifyLB1020WithReferencesAsync(
        string source,
        IReadOnlyList<MetadataReference> references,
        params (DiagnosticDescriptor Descriptor, int MarkupLocation, object[] Arguments)[] expectedDiagnostics)
    {
        var test = new CSharpAnalyzerTest<MissingDeclarationAnalyzer, DefaultVerifier>
        {
            ReferenceAssemblies = AnalyzerTest.Net10ReferenceAssemblies
        };

        test.TestState.Sources.Add(("/0/Test0.cs", source));
        test.TestState.AnalyzerConfigFiles.Add(("/.editorconfig", RequirePermission));
        AddLiteBusReferences(test);

        foreach (var reference in references)
        {
            test.TestState.AdditionalReferences.Add(reference);
        }

        foreach (var (descriptor, markupLocation, arguments) in expectedDiagnostics)
        {
            test.ExpectedDiagnostics.Add(
                new DiagnosticResult(descriptor)
                    .WithLocation(markupLocation)
                    .WithArguments(arguments));
        }

        return test.RunAsync(CancellationToken.None);
    }

    /// <summary>
    ///     Verifies LB1018 diagnostics for source compiled with additional metadata references.
    /// </summary>
    /// <param name="source">The source under test.</param>
    /// <param name="references">Additional metadata references for the compilation.</param>
    /// <param name="expectedDiagnostics">The expected diagnostics, empty when the compilation must be clean.</param>
    /// <returns>A task that completes when verification finishes.</returns>
    private static Task VerifyAuditWithReferencesAsync(
        string source,
        IReadOnlyList<MetadataReference> references,
        params (DiagnosticDescriptor Descriptor, int MarkupLocation, object[] Arguments)[] expectedDiagnostics)
    {
        var test = new CSharpAnalyzerTest<MissingAuditDeclarationAnalyzer, DefaultVerifier>
        {
            ReferenceAssemblies = AnalyzerTest.Net10ReferenceAssemblies
        };

        test.TestState.Sources.Add(("/0/Test0.cs", source));
        AddLiteBusReferences(test);

        foreach (var reference in references)
        {
            test.TestState.AdditionalReferences.Add(reference);
        }

        foreach (var (descriptor, markupLocation, arguments) in expectedDiagnostics)
        {
            test.ExpectedDiagnostics.Add(
                new DiagnosticResult(descriptor)
                    .WithLocation(markupLocation)
                    .WithArguments(arguments));
        }

        return test.RunAsync(CancellationToken.None);
    }

    /// <summary>
    ///     Adds the LiteBus contract references every analyzer test compilation requires.
    /// </summary>
    /// <param name="test">The analyzer test to extend.</param>
    private static void AddLiteBusReferences(
        CSharpAnalyzerTest<MissingDeclarationAnalyzer, DefaultVerifier> test)
    {
        AddLiteBusReferenceFiles(test.TestState.AdditionalReferences);
    }

    /// <summary>
    ///     Adds the LiteBus contract references every audit analyzer test compilation requires.
    /// </summary>
    /// <param name="test">The analyzer test to extend.</param>
    private static void AddLiteBusReferences(
        CSharpAnalyzerTest<MissingAuditDeclarationAnalyzer, DefaultVerifier> test)
    {
        AddLiteBusReferenceFiles(test.TestState.AdditionalReferences);
    }

    /// <summary>
    ///     Adds the LiteBus contract reference files to a reference collection.
    /// </summary>
    /// <param name="references">The reference collection to extend.</param>
    private static void AddLiteBusReferenceFiles(System.Collections.Generic.ICollection<MetadataReference> references)
    {
        references.Add(MetadataReference.CreateFromFile(
            typeof(ICommand).Assembly.Location));
        references.Add(MetadataReference.CreateFromFile(
            typeof(IEvent).Assembly.Location));
        references.Add(MetadataReference.CreateFromFile(
            typeof(IQuery<>).Assembly.Location));
        references.Add(MetadataReference.CreateFromFile(
            typeof(IInbox).Assembly.Location));
        references.Add(MetadataReference.CreateFromFile(
            typeof(IOutbox).Assembly.Location));
        references.Add(MetadataReference.CreateFromFile(
            typeof(HandlerPriorityAttribute).Assembly.Location));
        references.Add(MetadataReference.CreateFromFile(
            typeof(MessageContractAttribute).Assembly.Location));
        references.Add(MetadataReference.CreateFromFile(
            typeof(ITransportPublisher).Assembly.Location));
        references.Add(MetadataReference.CreateFromFile(
            typeof(AuditedAttribute).Assembly.Location));
    }
}
