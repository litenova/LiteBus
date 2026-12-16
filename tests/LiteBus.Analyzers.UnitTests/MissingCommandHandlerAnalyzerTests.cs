using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Auditing.Abstractions;
using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.UnitTests;

/// <summary>
///     Tests for the <see cref="MissingCommandHandlerAnalyzer" /> rule.
/// </summary>
public sealed class MissingCommandHandlerAnalyzerTests
{
    /// <summary>
    ///     Verifies that a command with a handler produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandWithHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  public Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                      => Task.CompletedTask;
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MissingCommandHandlerAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a command without a handler produces LB1008.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandWithoutHandler_ProducesDiagnostic()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;

                              public sealed record {|#0:CreateUserCommand|}(string Name) : ICommand;
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<MissingCommandHandlerAnalyzer>(
            source,
            DiagnosticDescriptors.MissingCommandHandler,
            0,
            "CreateUserCommand");
    }

    /// <summary>
    ///     Verifies that a derived command covered by a base handler produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task DerivedCommandWithBaseHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public abstract record BaseCommand : ICommand;

                              public sealed record SpecializedCommand : BaseCommand;

                              public sealed class BaseCommandHandler : ICommandHandler<BaseCommand>
                              {
                                  public Task HandleAsync(BaseCommand command, CancellationToken cancellationToken = default)
                                      => Task.CompletedTask;
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MissingCommandHandlerAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a command covered by an open generic handler produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandWithOpenGenericHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;

                              public sealed class GenericCommandHandler<TCommand> : ICommandHandler<TCommand>
                                  where TCommand : ICommand
                              {
                                  public Task HandleAsync(TCommand command, CancellationToken cancellationToken = default)
                                      => Task.CompletedTask;
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MissingCommandHandlerAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a result command covered only by an arity-2 open generic main handler produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ResultCommandWithArityTwoOpenGenericHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              using System;
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateProductCommand(string Name) : ICommand<Guid>;

                              public sealed class AuditHandler<TCommand, TResult> : ICommandHandler<TCommand, TResult>
                                  where TCommand : ICommand<TResult>
                              {
                                  public Task<TResult> HandleAsync(TCommand command, CancellationToken cancellationToken = default)
                                      => Task.FromResult<TResult>(default!);
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MissingCommandHandlerAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a void command covered only by an arity-2 open generic main handler still produces LB1008.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task VoidCommandWithOnlyArityTwoOpenGenericHandler_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record {|#0:DeleteUserCommand|}(string Name) : ICommand;

                              public sealed class AuditHandler<TCommand, TResult> : ICommandHandler<TCommand, TResult>
                                  where TCommand : ICommand<TResult>
                              {
                                  public Task<TResult> HandleAsync(TCommand command, CancellationToken cancellationToken = default)
                                      => Task.FromResult<TResult>(default!);
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<MissingCommandHandlerAnalyzer>(
            source,
            DiagnosticDescriptors.MissingCommandHandler,
            0,
            "DeleteUserCommand");
    }

    /// <summary>
    ///     Verifies that a command declared in a referenced assembly with a handler in the main project produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandInReferencedAssemblyWithHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed class CreateUserCommandHandler : ICommandHandler<Commands.CreateUserCommand>
                              {
                                  public Task HandleAsync(Commands.CreateUserCommand command, CancellationToken cancellationToken = default)
                                      => Task.CompletedTask;
                              }
                              """;

        const string referencedAssembly = """
                                          using LiteBus.Commands.Abstractions;

                                          namespace Commands;

                                          public sealed record CreateUserCommand(string Name) : ICommand;
                                          """;

        var commandsReference = MetadataReference.CreateFromFile(typeof(ICommand).Assembly.Location);
        var messagingReference = MetadataReference.CreateFromFile(typeof(HandlerPriorityAttribute).Assembly.Location);
        var referencedProject = AnalyzerTest.CompileToMetadataReference(
            "CommandsAssembly",
            referencedAssembly,
            commandsReference,
            messagingReference);

        return AnalyzerTest.VerifyNoDiagnosticsWithReferencesAsync<MissingCommandHandlerAnalyzer>(
            source,
            commandsReference,
            messagingReference,
            referencedProject);
    }

    /// <summary>
    ///     Verifies that a command declared only in a referenced assembly without a handler produces no diagnostic, because candidates are scoped to the analyzed assembly.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandInReferencedAssemblyWithoutHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              public sealed class Placeholder
                              {
                              }
                              """;

        const string referencedAssembly = """
                                          using LiteBus.Commands.Abstractions;

                                          namespace Commands;

                                          public sealed record CreateUserCommand(string Name) : ICommand;
                                          """;

        var commandsReference = MetadataReference.CreateFromFile(typeof(ICommand).Assembly.Location);
        var messagingReference = MetadataReference.CreateFromFile(typeof(HandlerPriorityAttribute).Assembly.Location);
        var referencedProject = AnalyzerTest.CompileToMetadataReference(
            "CommandsAssembly",
            referencedAssembly,
            commandsReference,
            messagingReference);

        return AnalyzerTest.VerifyNoDiagnosticsWithReferencesAsync<MissingCommandHandlerAnalyzer>(
            source,
            commandsReference,
            messagingReference,
            referencedProject);
    }

    /// <summary>
    ///     Verifies that a command declared in the analyzed assembly with its handler in a referenced assembly produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandWithHandlerInReferencedAssembly_ProducesNoDiagnostic()
    {
        const string source = """
                              using Contracts;

                              public sealed record SpecializedCommand : BaseCommand;
                              """;

        const string contractsAssembly = """
                                         using LiteBus.Commands.Abstractions;

                                         namespace Contracts;

                                         public abstract record BaseCommand : ICommand;
                                         """;

        const string handlersAssembly = """
                                        using System.Threading;
                                        using System.Threading.Tasks;
                                        using Contracts;
                                        using LiteBus.Commands.Abstractions;

                                        namespace Handlers;

                                        public sealed class BaseCommandHandler : ICommandHandler<BaseCommand>
                                        {
                                            public Task HandleAsync(BaseCommand command, CancellationToken cancellationToken = default)
                                                => Task.CompletedTask;
                                        }
                                        """;

        var commandsReference = MetadataReference.CreateFromFile(typeof(ICommand).Assembly.Location);
        var messagingReference = MetadataReference.CreateFromFile(typeof(HandlerPriorityAttribute).Assembly.Location);
        var contractsProject = AnalyzerTest.CompileToMetadataReference(
            "ContractsAssembly",
            contractsAssembly,
            commandsReference,
            messagingReference);
        var handlersProject = AnalyzerTest.CompileToMetadataReference(
            "HandlersAssembly",
            handlersAssembly,
            commandsReference,
            messagingReference,
            contractsProject);

        return AnalyzerTest.VerifyNoDiagnosticsWithReferencesAsync<MissingCommandHandlerAnalyzer>(
            source,
            commandsReference,
            messagingReference,
            contractsProject,
            handlersProject);
    }

    /// <summary>
    ///     Verifies that a command declared in the analyzed assembly with an open generic handler in a referenced assembly produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandWithOpenGenericHandlerInReferencedAssembly_ProducesNoDiagnostic()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              """;

        const string referencedAssembly = """
                                          using System.Threading;
                                          using System.Threading.Tasks;
                                          using LiteBus.Commands.Abstractions;

                                          namespace Handlers;

                                          public sealed class GenericCommandHandler<TCommand> : ICommandHandler<TCommand>
                                              where TCommand : ICommand
                                          {
                                              public Task HandleAsync(TCommand command, CancellationToken cancellationToken = default)
                                                  => Task.CompletedTask;
                                          }
                                          """;

        var commandsReference = MetadataReference.CreateFromFile(typeof(ICommand).Assembly.Location);
        var messagingReference = MetadataReference.CreateFromFile(typeof(HandlerPriorityAttribute).Assembly.Location);
        var referencedProject = AnalyzerTest.CompileToMetadataReference(
            "HandlersAssembly",
            referencedAssembly,
            commandsReference,
            messagingReference);

        return AnalyzerTest.VerifyNoDiagnosticsWithReferencesAsync<MissingCommandHandlerAnalyzer>(
            source,
            commandsReference,
            messagingReference,
            referencedProject);
    }

    /// <summary>
    ///     Verifies that a command without a handler in an assembly that names another registering assembly produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandInAssemblyNamingAnotherAssembly_ProducesNoDiagnostic()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              [assembly: MessageContractsRegisteredIn("LedgerModule")]

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MissingCommandHandlerAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a command without a handler in an assembly that names its own compilation still produces LB1008.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandInAssemblyNamingCurrentCompilation_ProducesDiagnostic()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              [assembly: MessageContractsRegisteredIn("TestProject")]

                              public sealed record {|#0:CreateUserCommand|}(string Name) : ICommand;
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<MissingCommandHandlerAnalyzer>(
            source,
            DiagnosticDescriptors.MissingCommandHandler,
            0,
            "CreateUserCommand");
    }

    /// <summary>
    ///     Verifies that when two commands share a compilation and only one has a handler, LB1008 is reported only for the unhandled command.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task TwoCommandsOneHandled_ProducesDiagnosticOnlyForUnhandledCommand()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  public Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                      => Task.CompletedTask;
                              }

                              public sealed record {|#0:DeleteUserCommand|}(string Name) : ICommand;
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<MissingCommandHandlerAnalyzer>(
            source,
            DiagnosticDescriptors.MissingCommandHandler,
            0,
            "DeleteUserCommand");
    }

    /// <summary>
    ///     Verifies that a command covered by a handler for an interface it implements produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandCoveredByInterfaceHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public interface IContractCommand : ICommand
                              {
                              }

                              public sealed record CreateUserCommand(string Name) : IContractCommand;

                              public sealed class CreateUserCommandHandler : ICommandHandler<IContractCommand>
                              {
                                  public Task HandleAsync(IContractCommand command, CancellationToken cancellationToken = default)
                                      => Task.CompletedTask;
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MissingCommandHandlerAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a command in a referenced assembly naming the analyzed compilation, with its handler in another referenced assembly, produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ReferencedCommandNamingCurrentWithHandlerInReferencedAssembly_ProducesNoDiagnostic()
    {
        const string source = """
                              public sealed class Placeholder
                              {
                              }
                              """;

        const string contractsSource = """
                                       using LiteBus.Commands.Abstractions;
                                       using LiteBus.Messaging.Abstractions;

                                       [assembly: MessageContractsRegisteredIn("TestProject")]

                                       namespace Contracts;

                                       public sealed record ProcessPaymentCommand(int PaymentId) : ICommand;
                                       """;

        const string handlersSource = """
                                      using System.Threading;
                                      using System.Threading.Tasks;
                                      using Contracts;
                                      using LiteBus.Commands.Abstractions;

                                      namespace Handlers;

                                      public sealed class ProcessPaymentCommandHandler : ICommandHandler<ProcessPaymentCommand>
                                      {
                                          public Task HandleAsync(ProcessPaymentCommand command, CancellationToken cancellationToken = default)
                                              => Task.CompletedTask;
                                      }
                                      """;

        var commandsReference = MetadataReference.CreateFromFile(typeof(ICommand).Assembly.Location);
        var messagingReference = MetadataReference.CreateFromFile(typeof(HandlerPriorityAttribute).Assembly.Location);
        var contractsProject = AnalyzerTest.CompileToMetadataReference(
            "ContractsAssembly",
            contractsSource,
            commandsReference,
            messagingReference);
        var handlersProject = AnalyzerTest.CompileToMetadataReference(
            "HandlersAssembly",
            handlersSource,
            commandsReference,
            messagingReference,
            contractsProject);

        return AnalyzerTest.VerifyNoDiagnosticsWithReferencesAsync<MissingCommandHandlerAnalyzer>(
            source,
            commandsReference,
            messagingReference,
            contractsProject,
            handlersProject);
    }
}
