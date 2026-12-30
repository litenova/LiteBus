using System.Globalization;
using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.UnitTests;

/// <summary>
///     Tests for the <see cref="NestedMediationInCommandHandlerAnalyzer" /> rule.
/// </summary>
public sealed class NestedMediationInCommandHandlerAnalyzerTests
{
    /// <summary>
    ///     An <c>.editorconfig</c> that reports nested mediation at warning.
    /// </summary>
    private const string ForbidNestedCommandsEnabled = """
                                                       is_global = true
                                                       litebus_forbid_nested_commands = true
                                                       """;

    /// <summary>
    ///     A per-file <c>.editorconfig</c> section that reports nested mediation at warning.
    /// </summary>
    private const string ForbidNestedCommandsPerTree = """
                                                       [*.cs]
                                                       litebus_forbid_nested_commands = true
                                                       """;

    /// <summary>
    ///     An <c>.editorconfig</c> that leaves nested mediation reporting off.
    /// </summary>
    private const string ForbidNestedCommandsDisabled = """
                                                        is_global = true
                                                        litebus_forbid_nested_commands = false
                                                        """;

    /// <summary>
    ///     Verifies that a command handler without mediation produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandHandlerWithoutMediation_ProducesNoDiagnostic()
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

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(source, ForbidNestedCommandsEnabled);
    }

    /// <summary>
    ///     Verifies that a command handler sending another command produces LB1023.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandHandlerSendingCommand_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              public sealed record AuditUserCommand(string Name) : ICommand;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  private readonly ICommandMediator _commandMediator;

                                  public CreateUserCommandHandler(ICommandMediator commandMediator)
                                  {
                                      _commandMediator = commandMediator;
                                  }

                                  public Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                      => {|#0:_commandMediator.SendAsync(new AuditUserCommand(command.Name), cancellationToken: cancellationToken)|};
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(
            source,
            ForbidNestedCommandsEnabled,
            (DiagnosticDescriptors.NestedMediationInCommandHandler, 0, ["CreateUserCommandHandler", "LiteBus.Commands.Abstractions.ICommandMediator.SendAsync"]));
    }

    /// <summary>
    ///     Verifies that a positional send through the mediator extension overload produces LB1023.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandHandlerSendingCommandThroughExtension_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              public sealed record AuditUserCommand(string Name) : ICommand;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  private readonly ICommandMediator _commandMediator;

                                  public CreateUserCommandHandler(ICommandMediator commandMediator)
                                  {
                                      _commandMediator = commandMediator;
                                  }

                                  public Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                      => {|#0:_commandMediator.SendAsync(new AuditUserCommand(command.Name), cancellationToken)|};
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(
            source,
            ForbidNestedCommandsEnabled,
            (DiagnosticDescriptors.NestedMediationInCommandHandler, 0, ["CreateUserCommandHandler", "LiteBus.Commands.Abstractions.ICommandMediator.SendAsync"]));
    }

    /// <summary>
    ///     Verifies that a result command handler sending another command produces LB1023.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ResultCommandHandlerSendingCommand_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand<int>;
                              public sealed record AuditUserCommand(string Name) : ICommand;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand, int>
                              {
                                  private readonly ICommandMediator _commandMediator;

                                  public CreateUserCommandHandler(ICommandMediator commandMediator)
                                  {
                                      _commandMediator = commandMediator;
                                  }

                                  public Task<int> HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                  {
                                      _ = {|#0:_commandMediator.SendAsync(new AuditUserCommand(command.Name), cancellationToken: cancellationToken)|};
                                      return Task.FromResult(1);
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(
            source,
            ForbidNestedCommandsEnabled,
            (DiagnosticDescriptors.NestedMediationInCommandHandler, 0, ["CreateUserCommandHandler", "LiteBus.Commands.Abstractions.ICommandMediator.SendAsync"]));
    }

    /// <summary>
    ///     Verifies that a command handler trying another command produces LB1023.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandHandlerTryingCommand_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              public sealed record AuditUserCommand(string Name) : ICommand;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  private readonly ICommandMediator _commandMediator;

                                  public CreateUserCommandHandler(ICommandMediator commandMediator)
                                  {
                                      _commandMediator = commandMediator;
                                  }

                                  public Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                  {
                                      _ = {|#0:_commandMediator.TrySendAsync(new AuditUserCommand(command.Name), cancellationToken: cancellationToken)|};
                                      return Task.CompletedTask;
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(
            source,
            ForbidNestedCommandsEnabled,
            (DiagnosticDescriptors.NestedMediationInCommandHandler, 0, ["CreateUserCommandHandler", "LiteBus.Commands.Abstractions.ICommandMediator.TrySendAsync"]));
    }

    /// <summary>
    ///     Verifies that a command handler publishing an event produces LB1023.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandHandlerPublishingEvent_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Events.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              public sealed record UserCreatedEvent(string Name) : IEvent;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  private readonly IEventMediator _eventMediator;

                                  public CreateUserCommandHandler(IEventMediator eventMediator)
                                  {
                                      _eventMediator = eventMediator;
                                  }

                                  public Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                      => {|#0:_eventMediator.PublishAsync(new UserCreatedEvent(command.Name), cancellationToken: cancellationToken)|};
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(
            source,
            ForbidNestedCommandsEnabled,
            (DiagnosticDescriptors.NestedMediationInCommandHandler, 0, ["CreateUserCommandHandler", "LiteBus.Events.Abstractions.IEventMediator.PublishAsync"]));
    }

    /// <summary>
    ///     Verifies that a command handler mediating another message produces LB1023.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandHandlerMediatingMessage_ProducesDiagnostic()
    {
        const string source = """
                              using System.Collections.Generic;
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;
                              using LiteBus.Auditing.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              public sealed record AuditUserCommand(string Name) : ICommand;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  private readonly IMessageMediator _mediator;

                                  public CreateUserCommandHandler(IMessageMediator mediator)
                                  {
                                      _mediator = mediator;
                                  }

                                  public Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                  {
                                      var request = new MessageMediationRequest<AuditUserCommand, Task>
                                      {
                                          MessageResolveStrategy = null!,
                                          MessageMediationStrategy = null!,
                                          Tags = new List<string>()
                                      };
                                      return {|#0:_mediator.Mediate(new AuditUserCommand(command.Name), request, cancellationToken)|};
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(
            source,
            ForbidNestedCommandsEnabled,
            (DiagnosticDescriptors.NestedMediationInCommandHandler, 0, ["CreateUserCommandHandler", "LiteBus.Messaging.Abstractions.IMessageMediator.Mediate"]));
    }

    /// <summary>
    ///     Verifies that mediating a query reads without nesting a unit of work and produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandHandlerMediatingQuery_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Collections.Generic;
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;
                              using LiteBus.Auditing.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              public sealed record GetUserQuery(string Name) : IQuery<string>;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  private readonly IMessageMediator _mediator;

                                  public CreateUserCommandHandler(IMessageMediator mediator)
                                  {
                                      _mediator = mediator;
                                  }

                                  public Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                  {
                                      var request = new MessageMediationRequest<GetUserQuery, Task<string>>
                                      {
                                          MessageResolveStrategy = null!,
                                          MessageMediationStrategy = null!,
                                          Tags = new List<string>()
                                      };
                                      _ = _mediator.Mediate(new GetUserQuery(command.Name), request, cancellationToken);
                                      return Task.CompletedTask;
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(source, ForbidNestedCommandsEnabled);
    }

    /// <summary>
    ///     Verifies that reading through <c>IQueryMediator</c> produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandHandlerQuerying_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public sealed record CreateUserCommand(int UserId) : ICommand;
                              public sealed record GetUserQuery(int UserId) : IQuery<string>;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  private readonly IQueryMediator _queryMediator;

                                  public CreateUserCommandHandler(IQueryMediator queryMediator)
                                  {
                                      _queryMediator = queryMediator;
                                  }

                                  public async Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                  {
                                      _ = await _queryMediator.QueryAsync(new GetUserQuery(command.UserId), cancellationToken).ConfigureAwait(false);
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(source, ForbidNestedCommandsEnabled);
    }

    /// <summary>
    ///     Verifies that an <c>EvaluateAsync</c> guard check produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandHandlerEvaluatingCommand_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  private readonly ICommandMediator _commandMediator;

                                  public CreateUserCommandHandler(ICommandMediator commandMediator)
                                  {
                                      _commandMediator = commandMediator;
                                  }

                                  public async Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                  {
                                      _ = await _commandMediator.EvaluateAsync(command, cancellationToken: cancellationToken).ConfigureAwait(false);
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(source, ForbidNestedCommandsEnabled);
    }

    /// <summary>
    ///     Verifies that a query handler sending a command produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryHandlerSendingCommand_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;
                              public sealed record AuditUserCommand(int UserId) : ICommand;

                              public sealed class GetUserQueryHandler : IQueryHandler<GetUserQuery, string>
                              {
                                  private readonly ICommandMediator _commandMediator;

                                  public GetUserQueryHandler(ICommandMediator commandMediator)
                                  {
                                      _commandMediator = commandMediator;
                                  }

                                  public Task<string> HandleAsync(GetUserQuery query, CancellationToken cancellationToken = default)
                                  {
                                      _ = _commandMediator.SendAsync(new AuditUserCommand(query.UserId), cancellationToken: cancellationToken);
                                      return Task.FromResult("user");
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(source, ForbidNestedCommandsEnabled);
    }

    /// <summary>
    ///     Verifies that an event handler publishing an event produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task EventHandlerPublishingEvent_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Events.Abstractions;

                              public sealed record UserCreatedEvent(string Name) : IEvent;
                              public sealed record WelcomeEmailEvent(string Name) : IEvent;

                              public sealed class UserCreatedEventHandler : IEventHandler<UserCreatedEvent>
                              {
                                  private readonly IEventMediator _eventMediator;

                                  public UserCreatedEventHandler(IEventMediator eventMediator)
                                  {
                                      _eventMediator = eventMediator;
                                  }

                                  public Task HandleAsync(UserCreatedEvent message, CancellationToken cancellationToken = default)
                                  {
                                      _ = _eventMediator.PublishAsync(new WelcomeEmailEvent(message.Name), cancellationToken: cancellationToken);
                                      return Task.CompletedTask;
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(source, ForbidNestedCommandsEnabled);
    }

    /// <summary>
    ///     Verifies that a messaging-level handler for a command produces LB1023.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task MessagingHandlerForCommand_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;
                              using LiteBus.Auditing.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              public sealed record AuditUserCommand(string Name) : ICommand;

                              public sealed class CreateUserMessageHandler : IAsyncMessageHandler<CreateUserCommand>
                              {
                                  private readonly ICommandMediator _commandMediator;

                                  public CreateUserMessageHandler(ICommandMediator commandMediator)
                                  {
                                      _commandMediator = commandMediator;
                                  }

                                  public Task HandleAsync(CreateUserCommand message, CancellationToken cancellationToken = default)
                                      => {|#0:_commandMediator.SendAsync(new AuditUserCommand(message.Name), cancellationToken: cancellationToken)|};
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(
            source,
            ForbidNestedCommandsEnabled,
            (DiagnosticDescriptors.NestedMediationInCommandHandler, 0, ["CreateUserMessageHandler", "LiteBus.Commands.Abstractions.ICommandMediator.SendAsync"]));
    }

    /// <summary>
    ///     Verifies that a messaging-level handler for a query produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task MessagingHandlerForQuery_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;
                              using LiteBus.Auditing.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;
                              public sealed record AuditUserCommand(int UserId) : ICommand;

                              public sealed class GetUserMessageHandler : IAsyncMessageHandler<GetUserQuery, string>
                              {
                                  private readonly ICommandMediator _commandMediator;

                                  public GetUserMessageHandler(ICommandMediator commandMediator)
                                  {
                                      _commandMediator = commandMediator;
                                  }

                                  public Task<string> HandleAsync(GetUserQuery message, CancellationToken cancellationToken = default)
                                  {
                                      _ = _commandMediator.SendAsync(new AuditUserCommand(message.UserId), cancellationToken: cancellationToken);
                                      return Task.FromResult("user");
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(source, ForbidNestedCommandsEnabled);
    }

    /// <summary>
    ///     Verifies that a command handler sending a batch of commands produces LB1023.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandHandlerSendingManyCommands_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              public sealed record AuditUserCommand(string Name) : ICommand;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  private readonly ICommandBatchMediator _batchMediator;

                                  public CreateUserCommandHandler(ICommandBatchMediator batchMediator)
                                  {
                                      _batchMediator = batchMediator;
                                  }

                                  public Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                  {
                                      _ = {|#0:_batchMediator.SendManyAsync(new ICommand[] { new AuditUserCommand(command.Name) }, cancellationToken: cancellationToken)|};
                                      return Task.CompletedTask;
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(
            source,
            ForbidNestedCommandsEnabled,
            (DiagnosticDescriptors.NestedMediationInCommandHandler, 0, ["CreateUserCommandHandler", "LiteBus.Commands.Abstractions.ICommandBatchMediator.SendManyAsync"]));
    }

    /// <summary>
    ///     Verifies that a command handler trying a batch of commands produces LB1023.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandHandlerTryingManyCommands_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              public sealed record AuditUserCommand(string Name) : ICommand;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  private readonly ICommandBatchMediator _batchMediator;

                                  public CreateUserCommandHandler(ICommandBatchMediator batchMediator)
                                  {
                                      _batchMediator = batchMediator;
                                  }

                                  public Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                  {
                                      _ = {|#0:_batchMediator.TrySendManyAsync(new ICommand[] { new AuditUserCommand(command.Name) }, cancellationToken: cancellationToken)|};
                                      return Task.CompletedTask;
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(
            source,
            ForbidNestedCommandsEnabled,
            (DiagnosticDescriptors.NestedMediationInCommandHandler, 0, ["CreateUserCommandHandler", "LiteBus.Commands.Abstractions.ICommandBatchMediator.TrySendManyAsync"]));
    }

    /// <summary>
    ///     Verifies that sending a batch of commands outside a command handler produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task BatchSendOutsideCommandHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;
                              public sealed record AuditUserCommand(int UserId) : ICommand;

                              public sealed class GetUserQueryHandler : IQueryHandler<GetUserQuery, string>
                              {
                                  private readonly ICommandBatchMediator _batchMediator;

                                  public GetUserQueryHandler(ICommandBatchMediator batchMediator)
                                  {
                                      _batchMediator = batchMediator;
                                  }

                                  public Task<string> HandleAsync(GetUserQuery query, CancellationToken cancellationToken = default)
                                  {
                                      _ = _batchMediator.SendManyAsync(new ICommand[] { new AuditUserCommand(query.UserId) }, cancellationToken: cancellationToken);
                                      return Task.FromResult("user");
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(source, ForbidNestedCommandsEnabled);
    }

    /// <summary>
    ///     Verifies that trying a batch of commands outside a command handler produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task BatchTrySendOutsideCommandHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Events.Abstractions;

                              public sealed record UserCreatedEvent(string Name) : IEvent;
                              public sealed record AuditUserCommand(string Name) : ICommand;

                              public sealed class UserCreatedEventHandler : IEventHandler<UserCreatedEvent>
                              {
                                  private readonly ICommandBatchMediator _batchMediator;

                                  public UserCreatedEventHandler(ICommandBatchMediator batchMediator)
                                  {
                                      _batchMediator = batchMediator;
                                  }

                                  public Task HandleAsync(UserCreatedEvent message, CancellationToken cancellationToken = default)
                                  {
                                      _ = _batchMediator.TrySendManyAsync(new ICommand[] { new AuditUserCommand(message.Name) }, cancellationToken: cancellationToken);
                                      return Task.CompletedTask;
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(source, ForbidNestedCommandsEnabled);
    }

    /// <summary>
    ///     Verifies that a command pre-handler sending another command produces LB1023.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandPreHandlerSendingCommand_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              public sealed record AuditUserCommand(string Name) : ICommand;

                              public sealed class CreateUserCommandPreHandler : ICommandPreHandler<CreateUserCommand>
                              {
                                  private readonly ICommandMediator _commandMediator;

                                  public CreateUserCommandPreHandler(ICommandMediator commandMediator)
                                  {
                                      _commandMediator = commandMediator;
                                  }

                                  public Task PreHandleAsync(CreateUserCommand message, CancellationToken cancellationToken = default)
                                      => {|#0:_commandMediator.SendAsync(new AuditUserCommand(message.Name), cancellationToken: cancellationToken)|};
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(
            source,
            ForbidNestedCommandsEnabled,
            (DiagnosticDescriptors.NestedMediationInCommandHandler, 0, ["CreateUserCommandPreHandler", "LiteBus.Commands.Abstractions.ICommandMediator.SendAsync"]));
    }

    /// <summary>
    ///     Verifies that a command post-handler sending another command produces LB1023.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandPostHandlerSendingCommand_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              public sealed record AuditUserCommand(string Name) : ICommand;

                              public sealed class CreateUserCommandPostHandler : ICommandPostHandler<CreateUserCommand>
                              {
                                  private readonly ICommandMediator _commandMediator;

                                  public CreateUserCommandPostHandler(ICommandMediator commandMediator)
                                  {
                                      _commandMediator = commandMediator;
                                  }

                                  public Task PostHandleAsync(CreateUserCommand message, object? messageResult, CancellationToken cancellationToken = default)
                                      => {|#0:_commandMediator.SendAsync(new AuditUserCommand(message.Name), cancellationToken: cancellationToken)|};
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(
            source,
            ForbidNestedCommandsEnabled,
            (DiagnosticDescriptors.NestedMediationInCommandHandler, 0, ["CreateUserCommandPostHandler", "LiteBus.Commands.Abstractions.ICommandMediator.SendAsync"]));
    }

    /// <summary>
    ///     Verifies that a messaging-level pre-handler for a command produces LB1023.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task MessagingPreHandlerForCommand_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              public sealed record AuditUserCommand(string Name) : ICommand;

                              public sealed class CreateUserMessagePreHandler : IMessagePreHandler<CreateUserCommand>
                              {
                                  private readonly ICommandMediator _commandMediator;

                                  public CreateUserMessagePreHandler(ICommandMediator commandMediator)
                                  {
                                      _commandMediator = commandMediator;
                                  }

                                  public Task PreHandleAsync(CreateUserCommand message, CancellationToken cancellationToken = default)
                                      => {|#0:_commandMediator.SendAsync(new AuditUserCommand(message.Name), cancellationToken: cancellationToken)|};
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(
            source,
            ForbidNestedCommandsEnabled,
            (DiagnosticDescriptors.NestedMediationInCommandHandler, 0, ["CreateUserMessagePreHandler", "LiteBus.Commands.Abstractions.ICommandMediator.SendAsync"]));
    }

    /// <summary>
    ///     Verifies that a messaging-level pre-handler for a query produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task MessagingPreHandlerForQuery_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;
                              public sealed record AuditUserCommand(int UserId) : ICommand;

                              public sealed class GetUserMessagePreHandler : IMessagePreHandler<GetUserQuery>
                              {
                                  private readonly ICommandMediator _commandMediator;

                                  public GetUserMessagePreHandler(ICommandMediator commandMediator)
                                  {
                                      _commandMediator = commandMediator;
                                  }

                                  public Task PreHandleAsync(GetUserQuery message, CancellationToken cancellationToken = default)
                                  {
                                      _ = _commandMediator.SendAsync(new AuditUserCommand(message.UserId), cancellationToken: cancellationToken);
                                      return Task.CompletedTask;
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(source, ForbidNestedCommandsEnabled);
    }

    /// <summary>
    ///     Verifies that a command pre-handler reading through <c>IQueryMediator</c> produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandPreHandlerQuerying_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public sealed record CreateUserCommand(int UserId) : ICommand;
                              public sealed record GetUserQuery(int UserId) : IQuery<string>;

                              public sealed class CreateUserCommandPreHandler : ICommandPreHandler<CreateUserCommand>
                              {
                                  private readonly IQueryMediator _queryMediator;

                                  public CreateUserCommandPreHandler(IQueryMediator queryMediator)
                                  {
                                      _queryMediator = queryMediator;
                                  }

                                  public async Task PreHandleAsync(CreateUserCommand message, CancellationToken cancellationToken = default)
                                  {
                                      _ = await _queryMediator.QueryAsync(new GetUserQuery(message.UserId), cancellationToken).ConfigureAwait(false);
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(source, ForbidNestedCommandsEnabled);
    }

    /// <summary>
    ///     Verifies that nested mediation without the option produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task NestingWithoutOption_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              public sealed record AuditUserCommand(string Name) : ICommand;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  private readonly ICommandMediator _commandMediator;

                                  public CreateUserCommandHandler(ICommandMediator commandMediator)
                                  {
                                      _commandMediator = commandMediator;
                                  }

                                  public Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                      => _commandMediator.SendAsync(new AuditUserCommand(command.Name), cancellationToken: cancellationToken);
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<NestedMediationInCommandHandlerAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that nested mediation with the option set to false produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task NestingWithOptionFalse_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              public sealed record AuditUserCommand(string Name) : ICommand;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  private readonly ICommandMediator _commandMediator;

                                  public CreateUserCommandHandler(ICommandMediator commandMediator)
                                  {
                                      _commandMediator = commandMediator;
                                  }

                                  public Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                      => _commandMediator.SendAsync(new AuditUserCommand(command.Name), cancellationToken: cancellationToken);
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(source, ForbidNestedCommandsDisabled);
    }

    /// <summary>
    ///     Verifies that a per-file <c>.editorconfig</c> section reports nested mediation at warning.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task PerTreeConfiguration_Applies()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              public sealed record AuditUserCommand(string Name) : ICommand;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  private readonly ICommandMediator _commandMediator;

                                  public CreateUserCommandHandler(ICommandMediator commandMediator)
                                  {
                                      _commandMediator = commandMediator;
                                  }

                                  public Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                      => {|#0:_commandMediator.SendAsync(new AuditUserCommand(command.Name), cancellationToken: cancellationToken)|};
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(
            source,
            ForbidNestedCommandsPerTree,
            (DiagnosticDescriptors.NestedMediationInCommandHandler, 0, ["CreateUserCommandHandler", "LiteBus.Commands.Abstractions.ICommandMediator.SendAsync"]));
    }

    /// <summary>
    ///     Verifies that mediating a read-only custom message through <c>IMessageMediator.MediateAsync</c> or
    ///     <c>TryMediateAsync</c> inside a command handler produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandHandlerMediatingReadOnlyMessage_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              public sealed record ReadQuotaMessage(string Name) : IReadOnlyMessage, IProducesResult<int>;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  private readonly IMessageMediator _messageMediator;

                                  public CreateUserCommandHandler(IMessageMediator messageMediator)
                                  {
                                      _messageMediator = messageMediator;
                                  }

                                  public async Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                  {
                                      _ = await _messageMediator.MediateAsync(new ReadQuotaMessage(command.Name), cancellationToken);
                                      _ = await _messageMediator.TryMediateAsync(new ReadQuotaMessage(command.Name), cancellationToken);
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(source, ForbidNestedCommandsEnabled);
    }

    /// <summary>
    ///     Verifies that mediating a non-read-only message through <c>IMessageMediator.MediateAsync</c> or
    ///     <c>TryMediateAsync</c> inside a command handler produces LB1023.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandHandlerMediatingNonReadOnlyMessage_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;
                              public sealed record RecordUsageBoundary(string Name) : IProducesResult<int>;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  private readonly IMessageMediator _messageMediator;

                                  public CreateUserCommandHandler(IMessageMediator messageMediator)
                                  {
                                      _messageMediator = messageMediator;
                                  }

                                  public async Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                  {
                                      _ = await {|#0:_messageMediator.MediateAsync(new RecordUsageBoundary(command.Name), cancellationToken)|};
                                      _ = await {|#1:_messageMediator.TryMediateAsync(new RecordUsageBoundary(command.Name), cancellationToken)|};
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<NestedMediationInCommandHandlerAnalyzer>(
            source,
            ForbidNestedCommandsEnabled,
            (DiagnosticDescriptors.NestedMediationInCommandHandler, 0, ["CreateUserCommandHandler", "LiteBus.Messaging.Abstractions.IMessageMediator.MediateAsync"]),
            (DiagnosticDescriptors.NestedMediationInCommandHandler, 1, ["CreateUserCommandHandler", "LiteBus.Messaging.Abstractions.IMessageMediator.TryMediateAsync"]));
    }

    /// <summary>
    ///     Verifies that the rule is a warning in <c>LiteBus.Handlers</c> that stays enabled by default.
    /// </summary>
    [Fact]
    public void Descriptor_IsWarningInHandlersCategoryAndEnabledByDefault()
    {
        Assert.Equal("LiteBus.Handlers", DiagnosticDescriptors.NestedMediationInCommandHandler.Category);
        Assert.Equal(DiagnosticSeverity.Warning, DiagnosticDescriptors.NestedMediationInCommandHandler.DefaultSeverity);
        Assert.True(DiagnosticDescriptors.NestedMediationInCommandHandler.IsEnabledByDefault);
    }

    /// <summary>
    ///     Verifies that the description names the runtime counterpart that forbids nested commands.
    /// </summary>
    [Fact]
    public void Descriptor_DescriptionNamesForbidNestedCommands()
    {
        Assert.Contains("ForbidNestedCommands()", DiagnosticDescriptors.NestedMediationInCommandHandler.Description.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    ///     Verifies that the description names the <c>.editorconfig</c> option that reports the rule.
    /// </summary>
    [Fact]
    public void Descriptor_DescriptionNamesForbidNestedCommandsOption()
    {
        Assert.Contains("litebus_forbid_nested_commands", DiagnosticDescriptors.NestedMediationInCommandHandler.Description.ToString(CultureInfo.InvariantCulture));
    }
}
