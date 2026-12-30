using System.Globalization;
using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.UnitTests;

/// <summary>
///     Tests for the <see cref="MultipleCommandsInMessageHandlerAnalyzer" /> rule (LB1036).
/// </summary>
public sealed class MultipleCommandsInMessageHandlerAnalyzerTests
{
    /// <summary>
    ///     An <c>.editorconfig</c> enabling LB1036.
    /// </summary>
    private const string EnabledConfig = """
                                         is_global = true
                                         litebus_forbid_multiple_commands_per_scope = true
                                         """;

    /// <summary>
    ///     Verifies that LB1036 reports nothing when the <c>.editorconfig</c> option is omitted.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task WithoutOption_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record BoundaryMessage;
                              public sealed record FirstCommand : ICommand;
                              public sealed record SecondCommand : ICommand;

                              public sealed class BoundaryMessageHandler : IAsyncMessageHandler<BoundaryMessage>
                              {
                                  private readonly ICommandMediator _commands;

                                  public BoundaryMessageHandler(ICommandMediator commands) => _commands = commands;

                                  public async Task HandleAsync(BoundaryMessage message, CancellationToken cancellationToken = default)
                                  {
                                      await _commands.SendAsync(new FirstCommand(), cancellationToken);
                                      await _commands.SendAsync(new SecondCommand(), cancellationToken);
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MultipleCommandsInMessageHandlerAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a boundary handler dispatching a single command produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task SingleCommandDispatch_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record BoundaryMessage : IProducesResult<int>;
                              public sealed record FirstCommand : ICommand<int>;

                              public sealed class BoundaryMessageHandler : IAsyncMessageHandler<BoundaryMessage, int>
                              {
                                  private readonly ICommandMediator _commands;

                                  public BoundaryMessageHandler(ICommandMediator commands) => _commands = commands;

                                  public Task<int> HandleAsync(BoundaryMessage message, CancellationToken cancellationToken = default)
                                      => _commands.SendAsync(new FirstCommand(), cancellationToken);
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<MultipleCommandsInMessageHandlerAnalyzer>(source, EnabledConfig);
    }

    /// <summary>
    ///     Verifies that two sequential command sends in one message handler report LB1036 on the second send.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task TwoSequentialCommands_ProducesDiagnosticOnSecond()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record BoundaryMessage;
                              public sealed record FirstCommand : ICommand;
                              public sealed record SecondCommand : ICommand;

                              public sealed class BoundaryMessageHandler : IAsyncMessageHandler<BoundaryMessage>
                              {
                                  private readonly ICommandMediator _commands;

                                  public BoundaryMessageHandler(ICommandMediator commands) => _commands = commands;

                                  public async Task HandleAsync(BoundaryMessage message, CancellationToken cancellationToken = default)
                                  {
                                      await _commands.SendAsync(new FirstCommand(), cancellationToken);
                                      await {|#0:_commands.SendAsync(new SecondCommand(), cancellationToken)|};
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<MultipleCommandsInMessageHandlerAnalyzer>(
            source,
            EnabledConfig,
            (DiagnosticDescriptors.MultipleCommandsInMessageHandler, 0, ["BoundaryMessageHandler", "LiteBus.Commands.Abstractions.ICommandMediator.SendAsync"]));
    }

    /// <summary>
    ///     Verifies that a command batch followed by another command reports LB1036.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task BatchFollowedByCommand_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record BoundaryMessage;
                              public sealed record FirstCommand : ICommand;
                              public sealed record SecondCommand : ICommand;

                              public sealed class BoundaryMessageHandler : IAsyncMessageHandler<BoundaryMessage>
                              {
                                  private readonly ICommandBatchMediator _batches;
                                  private readonly ICommandMediator _commands;

                                  public BoundaryMessageHandler(ICommandBatchMediator batches, ICommandMediator commands)
                                  {
                                      _batches = batches;
                                      _commands = commands;
                                  }

                                  public async Task HandleAsync(BoundaryMessage message, CancellationToken cancellationToken = default)
                                  {
                                      await _batches.SendManyAsync(new ICommand[] { new FirstCommand() }, cancellationToken: cancellationToken);
                                      await {|#0:_commands.TrySendAsync(new SecondCommand(), cancellationToken: cancellationToken)|};
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<MultipleCommandsInMessageHandlerAnalyzer>(
            source,
            EnabledConfig,
            (DiagnosticDescriptors.MultipleCommandsInMessageHandler, 0, ["BoundaryMessageHandler", "LiteBus.Commands.Abstractions.ICommandMediator.TrySendAsync"]));
    }

    /// <summary>
    ///     Verifies that a command send inside a loop reports LB1036.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandInsideLoop_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record BoundaryMessage(string[] Items);
                              public sealed record ProcessItemCommand(string Item) : ICommand;

                              public sealed class BoundaryMessageHandler : IAsyncMessageHandler<BoundaryMessage>
                              {
                                  private readonly ICommandMediator _commands;

                                  public BoundaryMessageHandler(ICommandMediator commands) => _commands = commands;

                                  public async Task HandleAsync(BoundaryMessage message, CancellationToken cancellationToken = default)
                                  {
                                      foreach (var item in message.Items)
                                      {
                                          await {|#0:_commands.SendAsync(new ProcessItemCommand(item), cancellationToken)|};
                                      }
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<MultipleCommandsInMessageHandlerAnalyzer>(
            source,
            EnabledConfig,
            (DiagnosticDescriptors.MultipleCommandsInMessageHandler, 0, ["BoundaryMessageHandler", "LiteBus.Commands.Abstractions.ICommandMediator.SendAsync"]));
    }

    /// <summary>
    ///     Verifies that mutually exclusive <c>if</c>/<c>else</c> branches do not produce LB1036.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task MutuallyExclusiveIfElseBranches_ProduceNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record BoundaryMessage(bool Upgrade);
                              public sealed record UpgradeCommand : ICommand;
                              public sealed record DowngradeCommand : ICommand;

                              public sealed class BoundaryMessageHandler : IAsyncMessageHandler<BoundaryMessage>
                              {
                                  private readonly ICommandMediator _commands;

                                  public BoundaryMessageHandler(ICommandMediator commands) => _commands = commands;

                                  public Task HandleAsync(BoundaryMessage message, CancellationToken cancellationToken = default)
                                  {
                                      if (message.Upgrade)
                                      {
                                          return _commands.SendAsync(new UpgradeCommand(), cancellationToken);
                                      }
                                      else
                                      {
                                          return _commands.SendAsync(new DowngradeCommand(), cancellationToken);
                                      }
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<MultipleCommandsInMessageHandlerAnalyzer>(source, EnabledConfig);
    }

    /// <summary>
    ///     Verifies that a guard-clause early return before a fallback command send does not produce LB1036.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task GuardClauseEarlyReturnBeforeSecondCommand_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record BoundaryMessage(bool Upgrade);
                              public sealed record UpgradeCommand : ICommand;
                              public sealed record DowngradeCommand : ICommand;

                              public sealed class BoundaryMessageHandler : IAsyncMessageHandler<BoundaryMessage>
                              {
                                  private readonly ICommandMediator _commands;

                                  public BoundaryMessageHandler(ICommandMediator commands) => _commands = commands;

                                  public async Task HandleAsync(BoundaryMessage message, CancellationToken cancellationToken = default)
                                  {
                                      if (message.Upgrade)
                                      {
                                          await _commands.SendAsync(new UpgradeCommand(), cancellationToken);
                                          return;
                                      }

                                      await _commands.SendAsync(new DowngradeCommand(), cancellationToken);
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<MultipleCommandsInMessageHandlerAnalyzer>(source, EnabledConfig);
    }

    /// <summary>
    ///     Verifies that mutually exclusive <c>switch</c> cases do not produce LB1036.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task MutuallyExclusiveSwitchCases_ProduceNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record BoundaryMessage(int Kind);
                              public sealed record FirstCommand : ICommand;
                              public sealed record SecondCommand : ICommand;

                              public sealed class BoundaryMessageHandler : IAsyncMessageHandler<BoundaryMessage>
                              {
                                  private readonly ICommandMediator _commands;

                                  public BoundaryMessageHandler(ICommandMediator commands) => _commands = commands;

                                  public Task HandleAsync(BoundaryMessage message, CancellationToken cancellationToken = default)
                                  {
                                      switch (message.Kind)
                                      {
                                          case 1:
                                              return _commands.SendAsync(new FirstCommand(), cancellationToken);
                                          default:
                                              return _commands.SendAsync(new SecondCommand(), cancellationToken);
                                      }
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<MultipleCommandsInMessageHandlerAnalyzer>(source, EnabledConfig);
    }

    /// <summary>
    ///     Verifies that event handlers and command handlers are excluded from LB1036.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task EventAndCommandHandlers_ProduceNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Events.Abstractions;

                              public sealed record SomeEvent : IEvent;
                              public sealed record FirstCommand : ICommand;
                              public sealed record SecondCommand : ICommand;

                              public sealed class SomeEventHandler : IEventHandler<SomeEvent>
                              {
                                  private readonly ICommandMediator _commands;

                                  public SomeEventHandler(ICommandMediator commands) => _commands = commands;

                                  public async Task HandleAsync(SomeEvent @event, CancellationToken cancellationToken = default)
                                  {
                                      await _commands.SendAsync(new FirstCommand(), cancellationToken);
                                      await _commands.SendAsync(new SecondCommand(), cancellationToken);
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<MultipleCommandsInMessageHandlerAnalyzer>(source, EnabledConfig);
    }

    /// <summary>
    ///     Verifies LB1036 descriptor metadata and runtime counterpart documentation.
    /// </summary>
    [Fact]
    public void Descriptor_MetadataMatchesConvention()
    {
        Assert.Equal("LB1036", DiagnosticDescriptors.MultipleCommandsInMessageHandler.Id);
        Assert.Equal("LiteBus.Handlers", DiagnosticDescriptors.MultipleCommandsInMessageHandler.Category);
        Assert.Equal(DiagnosticSeverity.Warning, DiagnosticDescriptors.MultipleCommandsInMessageHandler.DefaultSeverity);
        Assert.Contains("ForbidMultipleCommandsPerScope()", DiagnosticDescriptors.MultipleCommandsInMessageHandler.Description.ToString(CultureInfo.InvariantCulture));
        Assert.Contains("litebus_forbid_multiple_commands_per_scope", DiagnosticDescriptors.MultipleCommandsInMessageHandler.Description.ToString(CultureInfo.InvariantCulture));
    }
}
