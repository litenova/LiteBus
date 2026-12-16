using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;
using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.UnitTests;

/// <summary>
///     Tests for the <see cref="MissingIdempotencyReplayResultAnalyzer" /> rule (<c>LB1032</c>).
/// </summary>
public sealed class MissingIdempotencyReplayResultAnalyzerTests
{
    /// <summary>
    ///     Verifies that a keyed idempotency declaration on a void command produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task KeyedDefinitionOnVoidCommand_ProducesNoDiagnostic()
    {
        const string source = """
                              using System;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record VoidRefundCommand(Guid RefundId) : ICommand;

                              public sealed class VoidRefundCommandIdempotency : IIdempotencyDefinition<VoidRefundCommand>
                              {
                                  public IdempotencyDeclaration Idempotency =>
                                      IdempotencyDeclaration.KeyedBy<VoidRefundCommand>(command => command.RefundId.ToString());
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MissingIdempotencyReplayResultAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that setting <c>ReplayResult = true</c> on a keyed declaration for a result command produces no
    ///     diagnostic, including when chained with <c>WithFingerprint</c> and <c>ReleaseClaimWhen</c>.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task KeyedDefinitionWithReplayResultTrueAndChains_ProducesNoDiagnostic()
    {
        const string source = """
                              using System;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record RefundReceipt(bool IsTransient);
                              public sealed record SubmitRefundCommand(Guid RefundId, decimal Amount) : ICommand<RefundReceipt>;
                              public sealed record WebhookCommand(string Payload) : ICommand<string>;

                              public sealed class SubmitRefundCommandIdempotency : IIdempotencyDefinition<SubmitRefundCommand>
                              {
                                  public IdempotencyDeclaration Idempotency =>
                                      (IdempotencyDeclaration.KeyedBy<SubmitRefundCommand>(command => command.RefundId.ToString())
                                          with { ReplayResult = true, Scope = "refunds" })
                                          .WithFingerprint<SubmitRefundCommand>(command => command.Amount.ToString())
                                          .ReleaseClaimWhen<RefundReceipt>(receipt => receipt.IsTransient);
                              }

                              public sealed class WebhookCommandIdempotency : IIdempotencyDefinition<WebhookCommand>
                              {
                                  public IdempotencyDeclaration Idempotency =>
                                      IdempotencyDeclaration.KeyedByContext() with { ReplayResult = true };
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MissingIdempotencyReplayResultAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a non-constant <c>ReplayResult</c> expression is treated conservatively and produces no
    ///     diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task NonConstantReplayResult_ProducesNoDiagnostic()
    {
        const string source = """
                              using System;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record SubmitRefundCommand(Guid RefundId) : ICommand<Guid>;

                              public sealed class SubmitRefundCommandIdempotency : IIdempotencyDefinition<SubmitRefundCommand>
                              {
                                  private static bool ShouldReplay() => true;

                                  public IdempotencyDeclaration Idempotency =>
                                      IdempotencyDeclaration.KeyedBy<SubmitRefundCommand>(command => command.RefundId.ToString())
                                          with { ReplayResult = ShouldReplay() };
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MissingIdempotencyReplayResultAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that <c>IdempotencyDeclaration.Exempt</c> and delegated helper calls produce no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ExemptAndDelegatedHelperCalls_ProduceNoDiagnostic()
    {
        const string source = """
                              using System;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record FirstCommand(Guid Id) : ICommand<int>;
                              public sealed record SecondCommand(Guid Id) : ICommand<int>;
                              public sealed record ThirdCommand(Guid Id) : ICommand<int>;
                              public sealed record FourthCommand(Guid Id) : ICommand<int>;

                              public sealed class FirstCommandIdempotency : IIdempotencyDefinition<FirstCommand>
                              {
                                  public IdempotencyDeclaration Idempotency =>
                                      IdempotencyDeclaration.Exempt("Safe to repeat.");
                              }

                              public sealed class SecondCommandIdempotency : IIdempotencyDefinition<SecondCommand>
                              {
                                  public IdempotencyDeclaration Idempotency => BuildDeclaration();

                                  private static IdempotencyDeclaration BuildDeclaration() =>
                                      IdempotencyDeclaration.KeyedBy<SecondCommand>(command => command.Id.ToString());
                              }

                              public sealed class ThirdCommandDefinition : IMessageDefinition<ThirdCommand>
                              {
                                  public void Describe(IMessageDeclarations declarations)
                                  {
                                      declarations.Exempt<IdempotencyDeclaration>("Safe to repeat.");
                                      Configure(declarations);
                                  }

                                  private static void Configure(IMessageDeclarations declarations)
                                  {
                                  }
                              }

                              public sealed class CatalogDefinitions : IMultiMessageDefinition
                              {
                                  public void Describe(IMessageDeclarationCatalog catalog)
                                  {
                                      catalog.Describe<FourthCommand>(ConfigureFourth);
                                      catalog.Describe<ThirdCommand>(declarations => ConfigureFourth(declarations));
                                  }

                                  private static void ConfigureFourth(IMessageDeclarations declarations)
                                  {
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MissingIdempotencyReplayResultAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a custom typed <c>IMessageShortcut&lt;TCommand, TResult&gt;</c> in the same compilation
    ///     suppresses <c>LB1032</c>.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CustomTypedShortcutInSameCompilation_ProducesNoDiagnostic()
    {
        const string source = """
                              using System;
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record SubmitRefundCommand(Guid RefundId) : ICommand<Guid>;

                              public sealed class SubmitRefundCommandIdempotency : IIdempotencyDefinition<SubmitRefundCommand>
                              {
                                  public IdempotencyDeclaration Idempotency =>
                                      IdempotencyDeclaration.KeyedBy<SubmitRefundCommand>(command => command.RefundId.ToString());
                              }

                              public sealed class SubmitRefundReplayShortcut : ICommandShortcut<SubmitRefundCommand, Guid>
                              {
                                  public Task<Shortcut<Guid>> TryAnswerAsync(
                                      SubmitRefundCommand message,
                                      CancellationToken cancellationToken = default)
                                      => Task.FromResult(Shortcut<Guid>.None);
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MissingIdempotencyReplayResultAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a custom typed shortcut in a referenced assembly suppresses <c>LB1032</c>.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CustomTypedShortcutInReferencedAssembly_ProducesNoDiagnostic()
    {
        const string contractsSource = """
                                       using System;
                                       using System.Threading;
                                       using System.Threading.Tasks;
                                       using LiteBus.Commands.Abstractions;
                                       using LiteBus.Messaging.Abstractions;

                                       namespace ReferencedContracts;

                                       public sealed record SubmitRefundCommand(Guid RefundId) : ICommand<Guid>;

                                       public sealed class ReferencedReplayShortcut : ICommandShortcut<SubmitRefundCommand, Guid>
                                       {
                                           public Task<Shortcut<Guid>> TryAnswerAsync(
                                               SubmitRefundCommand message,
                                               CancellationToken cancellationToken = default)
                                               => Task.FromResult(Shortcut<Guid>.None);
                                       }
                                       """;

        var contractsReference = AnalyzerTest.CompileToMetadataReference(
            "ReferencedContracts",
            contractsSource,
            MetadataReference.CreateFromFile(typeof(ICommand).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(IMessageShortcut<,>).Assembly.Location));

        const string source = """
                              using LiteBus.Messaging.Abstractions;
                              using ReferencedContracts;

                              public sealed class SubmitRefundCommandIdempotency : IIdempotencyDefinition<SubmitRefundCommand>
                              {
                                  public IdempotencyDeclaration Idempotency =>
                                      IdempotencyDeclaration.KeyedBy<SubmitRefundCommand>(command => command.RefundId.ToString());
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsWithReferencesAsync<MissingIdempotencyReplayResultAnalyzer>(
            source,
            contractsReference);
    }

    /// <summary>
    ///     Verifies that <c>IIdempotencyDefinition&lt;TCommand&gt;</c> using <c>KeyedBy</c> or <c>KeyedByContext</c>
    ///     without <c>ReplayResult = true</c> reports <c>LB1032</c>.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task KeyedDefinitionWithoutReplayResult_ProducesDiagnostic()
    {
        const string source = """
                              using System;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record SubmitRefundCommand(Guid RefundId, decimal Amount) : ICommand<Guid>;
                              public sealed record WebhookCommand(string Raw) : ICommand<string>;

                              public sealed class SubmitRefundCommandIdempotency : IIdempotencyDefinition<SubmitRefundCommand>
                              {
                                  public IdempotencyDeclaration Idempotency =>
                                      {|#0:IdempotencyDeclaration.KeyedBy<SubmitRefundCommand>(command => command.RefundId.ToString())
                                          .WithFingerprint<SubmitRefundCommand>(command => command.Amount.ToString())
                                          .ReleaseClaimWhen<Guid>(id => id == Guid.Empty)
                                          with { Scope = "refunds" }|};
                              }

                              public sealed class WebhookCommandIdempotency : IIdempotencyDefinition<WebhookCommand>
                              {
                                  public IdempotencyDeclaration Idempotency =>
                                      {|#1:IdempotencyDeclaration.KeyedByContext()|};
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticsAsync<MissingIdempotencyReplayResultAnalyzer>(
            source,
            (DiagnosticDescriptors.MissingIdempotencyReplayResult, 0, ["SubmitRefundCommand", "Guid"]),
            (DiagnosticDescriptors.MissingIdempotencyReplayResult, 1, ["WebhookCommand", "string"]));
    }

    /// <summary>
    ///     Verifies that explicitly setting <c>ReplayResult = false</c> reports <c>LB1032</c>.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ExplicitReplayResultFalse_ProducesDiagnostic()
    {
        const string source = """
                              using System;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record SubmitRefundCommand(Guid RefundId) : ICommand<int>;

                              public sealed class SubmitRefundCommandIdempotency : IIdempotencyDefinition<SubmitRefundCommand>
                              {
                                  public IdempotencyDeclaration Idempotency =>
                                      {|#0:(IdempotencyDeclaration.KeyedBy<SubmitRefundCommand>(command => command.RefundId.ToString())
                                          with { ReplayResult = true })
                                          with { ReplayResult = false }|};
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<MissingIdempotencyReplayResultAnalyzer>(
            source,
            DiagnosticDescriptors.MissingIdempotencyReplayResult,
            0,
            "SubmitRefundCommand",
            "int");
    }

    /// <summary>
    ///     Verifies that <c>IMessageDefinition&lt;TCommand, IdempotencyDeclaration&gt;</c> (both implicit and explicit
    ///     <c>Value</c> property implementations) without <c>ReplayResult = true</c> reports <c>LB1032</c>.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task GenericMessageDefinitionWithoutReplayResult_ProducesDiagnostic()
    {
        const string source = """
                              using System;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record FirstResultCommand(Guid Id) : ICommand<string>;
                              public sealed record SecondResultCommand(Guid Id) : ICommand<bool>;

                              public sealed class FirstResultCommandDefinition
                                  : IMessageDefinition<FirstResultCommand, IdempotencyDeclaration>
                              {
                                  public IdempotencyDeclaration Value =>
                                      {|#0:IdempotencyDeclaration.KeyedBy<FirstResultCommand>(command => command.Id.ToString())|};
                              }

                              public sealed class SecondResultCommandDefinition
                                  : IMessageDefinition<SecondResultCommand, IdempotencyDeclaration>
                              {
                                  IdempotencyDeclaration IMessageDefinition<SecondResultCommand, IdempotencyDeclaration>.Value
                                  {
                                      get
                                      {
                                          return {|#1:IdempotencyDeclaration.KeyedByContext()|};
                                      }
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticsAsync<MissingIdempotencyReplayResultAnalyzer>(
            source,
            (DiagnosticDescriptors.MissingIdempotencyReplayResult, 0, ["FirstResultCommand", "string"]),
            (DiagnosticDescriptors.MissingIdempotencyReplayResult, 1, ["SecondResultCommand", "bool"]));
    }

    /// <summary>
    ///     Verifies that <c>IMessageDefinition&lt;TCommand&gt;.Describe</c> declaring keyed idempotency without
    ///     <c>ReplayResult = true</c> reports <c>LB1032</c>, while <c>ReplayResult = true</c> stays clean.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task DescribeMethodWithoutReplayResult_ProducesDiagnostic()
    {
        const string source = """
                              using System;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record FirstResultCommand(Guid Id) : ICommand<Guid>;
                              public sealed record SecondResultCommand(Guid Id) : ICommand<Guid>;

                              public sealed class FirstResultCommandDefinition : IMessageDefinition<FirstResultCommand>
                              {
                                  public void Describe(IMessageDeclarations declarations)
                                  {
                                      declarations.Declare<IdempotencyDeclaration>(
                                          {|#0:IdempotencyDeclaration.KeyedBy<FirstResultCommand>(command => command.Id.ToString())|});
                                  }
                              }

                              public sealed class SecondResultCommandDefinition : IMessageDefinition<SecondResultCommand>
                              {
                                  public void Describe(IMessageDeclarations declarations)
                                  {
                                      declarations.Declare<IdempotencyDeclaration>(
                                          IdempotencyDeclaration.KeyedBy<SecondResultCommand>(command => command.Id.ToString())
                                              with { ReplayResult = true });
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<MissingIdempotencyReplayResultAnalyzer>(
            source,
            DiagnosticDescriptors.MissingIdempotencyReplayResult,
            0,
            "FirstResultCommand",
            "Guid");
    }

    /// <summary>
    ///     Verifies that <c>IMultiMessageDefinition</c> catalog lambdas using <c>Describe</c> and <c>Replace</c>
    ///     without <c>ReplayResult = true</c> report <c>LB1032</c>.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task MultiMessageCatalogWithoutReplayResult_ProducesDiagnostic()
    {
        const string source = """
                              using System;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record FirstResultCommand(Guid Id) : ICommand<int>;
                              public sealed record SecondResultCommand(Guid Id) : ICommand<string>;
                              public sealed record CoveredResultCommand(Guid Id) : ICommand<Guid>;
                              public sealed record VoidCatalogCommand(Guid Id) : ICommand;

                              public sealed class BillingCatalog : IMultiMessageDefinition
                              {
                                  public void Describe(IMessageDeclarationCatalog catalog)
                                  {
                                      catalog
                                          .Describe<FirstResultCommand>(declarations =>
                                              declarations.Declare<IdempotencyDeclaration>(
                                                  {|#0:IdempotencyDeclaration.KeyedBy<FirstResultCommand>(command => command.Id.ToString())|}))
                                          .Replace(typeof(SecondResultCommand), declarations =>
                                              declarations.Declare(
                                                  {|#1:IdempotencyDeclaration.KeyedByContext()|}))
                                          .Describe<CoveredResultCommand>(declarations =>
                                              declarations.Declare<IdempotencyDeclaration>(
                                                  IdempotencyDeclaration.KeyedBy<CoveredResultCommand>(command => command.Id.ToString())
                                                      with { ReplayResult = true }))
                                          .Describe<VoidCatalogCommand>(declarations =>
                                              declarations.Declare<IdempotencyDeclaration>(
                                                  IdempotencyDeclaration.KeyedBy<VoidCatalogCommand>(command => command.Id.ToString())));
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticsAsync<MissingIdempotencyReplayResultAnalyzer>(
            source,
            (DiagnosticDescriptors.MissingIdempotencyReplayResult, 0, ["FirstResultCommand", "int"]),
            (DiagnosticDescriptors.MissingIdempotencyReplayResult, 1, ["SecondResultCommand", "string"]));
    }

    /// <summary>
    ///     Verifies that an untyped shortcut or built-in <c>IdempotentCommandShortcut</c> does not suppress
    ///     <c>LB1032</c>.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task UntypedShortcutAndBuiltInIdempotentCommandShortcut_StillProduceDiagnostic()
    {
        const string source = """
                              using System;
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record SubmitRefundCommand(Guid RefundId) : ICommand<Guid>;

                              public sealed class SubmitRefundCommandIdempotency : IIdempotencyDefinition<SubmitRefundCommand>
                              {
                                  public IdempotencyDeclaration Idempotency =>
                                      {|#0:IdempotencyDeclaration.KeyedBy<SubmitRefundCommand>(command => command.RefundId.ToString())|};
                              }

                              public sealed class UntypedShortcut : ICommandShortcut<SubmitRefundCommand>
                              {
                                  public Task<Shortcut> TryAnswerAsync(
                                      SubmitRefundCommand message,
                                      CancellationToken cancellationToken = default)
                                      => Task.FromResult(Shortcut.None);
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<MissingIdempotencyReplayResultAnalyzer>(
            source,
            DiagnosticDescriptors.MissingIdempotencyReplayResult,
            0,
            "SubmitRefundCommand",
            "Guid");
    }

    /// <summary>
    ///     Verifies that inherited <c>Idempotency</c> definitions from a generic base class report <c>LB1032</c> only
    ///     for concrete subclasses whose command produces a result.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task InheritedBaseDefinition_ReportsForResultCommandOnly()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record ResultCommand : ICommand<string>;
                              public sealed record VoidCommand : ICommand;

                              public abstract class BaseContextIdempotency<TCommand> : IIdempotencyDefinition<TCommand>
                                  where TCommand : notnull
                              {
                                  public virtual IdempotencyDeclaration Idempotency =>
                                      {|#0:IdempotencyDeclaration.KeyedByContext()|};
                              }

                              public sealed class ResultCommandIdempotency : BaseContextIdempotency<ResultCommand>;
                              public sealed class VoidCommandIdempotency : BaseContextIdempotency<VoidCommand>;
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<MissingIdempotencyReplayResultAnalyzer>(
            source,
            DiagnosticDescriptors.MissingIdempotencyReplayResult,
            0,
            "ResultCommand",
            "string");
    }

    /// <summary>
    ///     Verifies that per-file IDE analysis does not emit compilation-end diagnostics.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public async Task PerFileAnalysis_ProducesNoDiagnostics()
    {
        const string source = """
                              using System;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record SubmitRefundCommand(Guid RefundId) : ICommand<Guid>;

                              public sealed class SubmitRefundCommandIdempotency : IIdempotencyDefinition<SubmitRefundCommand>
                              {
                                  public IdempotencyDeclaration Idempotency =>
                                      IdempotencyDeclaration.KeyedBy<SubmitRefundCommand>(command => command.RefundId.ToString());
                              }
                              """;

        const string secondFile = """
                                  public sealed class UnrelatedType;
                                  """;

        var compilation = await AnalyzerTest.CreateCompilationAsync([source, secondFile]).ConfigureAwait(false);
        var diagnostics = await AnalyzerTest.GetPerFileDiagnosticsAsync(
            compilation,
            0,
            new MissingIdempotencyReplayResultAnalyzer()).ConfigureAwait(false);

        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.MissingIdempotencyReplayResult);
    }
}
