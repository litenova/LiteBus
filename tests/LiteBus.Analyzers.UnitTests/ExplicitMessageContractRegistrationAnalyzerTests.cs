namespace LiteBus.Analyzers.UnitTests;

/// <summary>
///     Tests for the <see cref="ExplicitMessageContractRegistrationAnalyzer" /> rule.
/// </summary>
public sealed class ExplicitMessageContractRegistrationAnalyzerTests
{
    /// <summary>
    ///     Verifies attributed durable messages without explicit registration produce LB1017.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task AttributedMessageWithoutExplicitRegistration_ProducesDiagnostic()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              [MessageContract("payments.process-payment", 1)]
                              public sealed record {|#0:ProcessPaymentCommand|}(int PaymentId) : ICommand;
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<ExplicitMessageContractRegistrationAnalyzer>(
            source,
            DiagnosticDescriptors.ExplicitMessageContractRegistration,
            0,
            "ProcessPaymentCommand");
    }

    /// <summary>
    ///     Verifies explicit <c>Contracts.Register&lt;T&gt;</c> satisfies the explicit registration rule.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task AttributedMessageWithExplicitRegister_ProducesNoDiagnostic()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              [MessageContract("payments.process-payment", 1)]
                              public sealed record ProcessPaymentCommand(int PaymentId) : ICommand;

                              public static class ModuleConfiguration
                              {
                                  public static void Configure(MessageContractBuilder contracts)
                                  {
                                      contracts.Register<ProcessPaymentCommand>("payments.process-payment", 1);
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<ExplicitMessageContractRegistrationAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a <c>Register</c> extension on <c>IContractWriter</c> satisfies the explicit registration rule.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task AttributedMessageRegisteredThroughWriterExtension_ProducesNoDiagnostic()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              [MessageContract("payments.process-payment", 1)]
                              public sealed record ProcessPaymentCommand(int PaymentId) : ICommand;

                              public static class ModuleConfiguration
                              {
                                  public static void Configure(IContractWriter contracts)
                                  {
                                      contracts.Register<ProcessPaymentCommand>();
                                  }
                              }

                              public static class ContractWriterExtensions
                              {
                                  public static void Register<TMessage>(this IContractWriter writer)
                                      where TMessage : notnull
                                  {
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<ExplicitMessageContractRegistrationAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies a contract scan through <c>Assembly.GetExecutingAssembly()</c> satisfies the explicit registration rule.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task AttributedMessageCoveredByExecutingAssemblyScan_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Reflection;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              [MessageContract("payments.process-payment", 1)]
                              public sealed record ProcessPaymentCommand(int PaymentId) : ICommand;

                              public static class ModuleConfiguration
                              {
                                  public static void Configure(ContractsRegistry contracts)
                                  {
                                      contracts.RegisterFromAssembly(Assembly.GetExecutingAssembly());
                                  }
                              }

                              public sealed class ContractsRegistry
                              {
                                  public void RegisterFromAssembly(Assembly assembly)
                                  {
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<ExplicitMessageContractRegistrationAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies a contract scan through a local holding <c>typeof(T).Assembly</c> satisfies the explicit registration rule.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task AttributedMessageCoveredByLocalAssemblyVariable_ProducesNoDiagnostic()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              [MessageContract("payments.process-payment", 1)]
                              public sealed record ProcessPaymentCommand(int PaymentId) : ICommand;

                              public static class ModuleConfiguration
                              {
                                  public static void Configure(ContractsRegistry contracts)
                                  {
                                      var assembly = typeof(ProcessPaymentCommand).Assembly;
                                      contracts.RegisterFromAssembly(assembly);
                                  }
                              }

                              public sealed class ContractsRegistry
                              {
                                  public void RegisterFromAssembly(System.Reflection.Assembly assembly)
                                  {
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<ExplicitMessageContractRegistrationAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies <c>RegisterFromAssembly</c> satisfies the explicit registration rule for attributed types.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task AttributedMessageCoveredByRegisterFromAssembly_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Reflection;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              [MessageContract("payments.process-payment", 1)]
                              public sealed record ProcessPaymentCommand(int PaymentId) : ICommand;

                              public static class ModuleConfiguration
                              {
                                  public static void Configure(ContractsRegistry contracts)
                                  {
                                      contracts.RegisterFromAssembly(typeof(ProcessPaymentCommand).Assembly);
                                  }
                              }

                              public sealed class ContractsRegistry
                              {
                                  public void RegisterFromAssembly(Assembly assembly)
                                  {
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<ExplicitMessageContractRegistrationAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies an attributed record struct command without explicit registration produces LB1017.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task AttributedRecordStructCommandWithoutExplicitRegistration_ProducesDiagnostic()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              [MessageContract("payments.process-payment", 1)]
                              public readonly record struct {|#0:ProcessPaymentCommand|}(int PaymentId) : ICommand;
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<ExplicitMessageContractRegistrationAnalyzer>(
            source,
            DiagnosticDescriptors.ExplicitMessageContractRegistration,
            0,
            "ProcessPaymentCommand");
    }

    /// <summary>
    ///     Verifies an attributed record struct command with explicit registration produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task AttributedRecordStructCommandWithExplicitRegister_ProducesNoDiagnostic()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              [MessageContract("payments.process-payment", 1)]
                              public readonly record struct ProcessPaymentCommand(int PaymentId) : ICommand;

                              public static class ModuleConfiguration
                              {
                                  public static void Configure(MessageContractBuilder contracts)
                                  {
                                      contracts.Register<ProcessPaymentCommand>("payments.process-payment", 1);
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<ExplicitMessageContractRegistrationAnalyzer>(source);
    }
}
