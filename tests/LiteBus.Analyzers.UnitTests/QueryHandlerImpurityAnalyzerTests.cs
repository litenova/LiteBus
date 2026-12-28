namespace LiteBus.Analyzers.UnitTests;

/// <summary>
///     Tests for the <see cref="QueryHandlerImpurityAnalyzer" /> rule.
/// </summary>
public sealed class QueryHandlerImpurityAnalyzerTests
{
    /// <summary>
    ///     Verifies that a pure query handler produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task PureQueryHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Queries.Abstractions;

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;

                              public sealed class GetUserQueryHandler : IQueryHandler<GetUserQuery, string>
                              {
                                  public Task<string> HandleAsync(GetUserQuery query, CancellationToken cancellationToken = default)
                                      => Task.FromResult("user");
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<QueryHandlerImpurityAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a query handler holding <c>IQueryMediator</c> in a field produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryHandlerWithQueryMediatorField_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Queries.Abstractions;

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;

                              public sealed class GetUserQueryHandler : IQueryHandler<GetUserQuery, string>
                              {
                                  private readonly IQueryMediator _queryMediator;

                                  public GetUserQueryHandler(IQueryMediator queryMediator)
                                  {
                                      _queryMediator = queryMediator;
                                  }

                                  public Task<string> HandleAsync(GetUserQuery query, CancellationToken cancellationToken = default)
                                      => Task.FromResult("user");
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<QueryHandlerImpurityAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a query handler depending on a command mediator produces LB1003.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryHandlerWithCommandMediator_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;

                              public sealed class GetUserQueryHandler : IQueryHandler<GetUserQuery, string>
                              {
                                  private readonly ICommandMediator {|#0:_commandMediator|};

                                  public GetUserQueryHandler(ICommandMediator commandMediator)
                                  {
                                      _commandMediator = commandMediator;
                                  }

                                  public Task<string> HandleAsync(GetUserQuery query, CancellationToken cancellationToken = default)
                                      => Task.FromResult("user");
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<QueryHandlerImpurityAnalyzer>(
            source,
            DiagnosticDescriptors.QueryHandlerImpurity,
            0,
            "GetUserQueryHandler",
            "LiteBus.Commands.Abstractions.ICommandMediator");
    }

    /// <summary>
    ///     Verifies that a query handler depending on <see cref="LiteBus.Inbox.Abstractions.IInbox" /> produces LB1003.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryHandlerWithInbox_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Inbox.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;

                              public sealed class GetUserQueryHandler : IQueryHandler<GetUserQuery, string>
                              {
                                  public GetUserQueryHandler(IInbox {|#0:inbox|})
                                  {
                                  }

                                  public Task<string> HandleAsync(GetUserQuery query, CancellationToken cancellationToken = default)
                                      => Task.FromResult("user");
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<QueryHandlerImpurityAnalyzer>(
            source,
            DiagnosticDescriptors.QueryHandlerImpurity,
            0,
            "GetUserQueryHandler",
            "LiteBus.Inbox.Abstractions.IInbox");
    }

    /// <summary>
    ///     Verifies that a query handler depending on <c>ITransactionalInbox</c> produces LB1003.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryHandlerWithTransactionalInbox_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Inbox.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;

                              public sealed class GetUserQueryHandler : IQueryHandler<GetUserQuery, string>
                              {
                                  public GetUserQueryHandler(IInboxStore {|#0:store|})
                                  {
                                  }

                                  public Task<string> HandleAsync(GetUserQuery query, CancellationToken cancellationToken = default)
                                      => Task.FromResult("user");
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<QueryHandlerImpurityAnalyzer>(
            source,
            DiagnosticDescriptors.QueryHandlerImpurity,
            0,
            "GetUserQueryHandler",
            "LiteBus.Inbox.Abstractions.IInboxStore");
    }

    /// <summary>
    ///     Verifies that a query handler depending on <c>ITransactionalInbox</c> produces LB1003.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryHandlerWithTransactionalInboxWriter_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Inbox.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;

                              public sealed class GetUserQueryHandler : IQueryHandler<GetUserQuery, string>
                              {
                                  public GetUserQueryHandler(ITransactionalInbox {|#0:inbox|})
                                  {
                                  }

                                  public Task<string> HandleAsync(GetUserQuery query, CancellationToken cancellationToken = default)
                                      => Task.FromResult("user");
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<QueryHandlerImpurityAnalyzer>(
            source,
            DiagnosticDescriptors.QueryHandlerImpurity,
            0,
            "GetUserQueryHandler",
            "LiteBus.Inbox.Abstractions.ITransactionalInbox");
    }

    /// <summary>
    ///     Verifies that a query handler depending on <c>ITransactionalOutbox</c> produces LB1003.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryHandlerWithTransactionalOutboxWriter_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Outbox.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;

                              public sealed class GetUserQueryHandler : IQueryHandler<GetUserQuery, string>
                              {
                                  public GetUserQueryHandler(ITransactionalOutbox {|#0:outbox|})
                                  {
                                  }

                                  public Task<string> HandleAsync(GetUserQuery query, CancellationToken cancellationToken = default)
                                      => Task.FromResult("user");
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<QueryHandlerImpurityAnalyzer>(
            source,
            DiagnosticDescriptors.QueryHandlerImpurity,
            0,
            "GetUserQueryHandler",
            "LiteBus.Outbox.Abstractions.ITransactionalOutbox");
    }

    /// <summary>
    ///     Verifies that a query handler depending on <c>ITransactionalOutbox&lt;TContext&gt;</c> produces LB1003.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryHandlerWithGenericTransactionalOutboxWriter_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Outbox.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public sealed class AppDbContext
                              {
                              }

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;

                              public sealed class GetUserQueryHandler : IQueryHandler<GetUserQuery, string>
                              {
                                  public GetUserQueryHandler(ITransactionalOutbox<AppDbContext> {|#0:outbox|})
                                  {
                                  }

                                  public Task<string> HandleAsync(GetUserQuery query, CancellationToken cancellationToken = default)
                                      => Task.FromResult("user");
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<QueryHandlerImpurityAnalyzer>(
            source,
            DiagnosticDescriptors.QueryHandlerImpurity,
            0,
            "GetUserQueryHandler",
            "LiteBus.Outbox.Abstractions.ITransactionalOutbox`1");
    }

    /// <summary>
    ///     Verifies that a query handler depending on <c>ITransportPublisher</c> produces LB1003.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task StreamQueryHandlerWithCommandMediator_ProducesDiagnostic()
    {
        const string source = """
                              using System.Collections.Generic;
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public sealed record StreamUsersQuery : IStreamQuery<string>;

                              public sealed class StreamUsersQueryHandler : IStreamQueryHandler<StreamUsersQuery, string>
                              {
                                  private readonly ICommandMediator {|#0:_commandMediator|};

                                  public StreamUsersQueryHandler(ICommandMediator commandMediator)
                                  {
                                      _commandMediator = commandMediator;
                                  }

                                  public IAsyncEnumerable<string> StreamAsync(StreamUsersQuery query, CancellationToken cancellationToken = default)
                                      => Empty();

                                  private static async IAsyncEnumerable<string> Empty()
                                  {
                                      yield break;
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<QueryHandlerImpurityAnalyzer>(
            source,
            DiagnosticDescriptors.QueryHandlerImpurity,
            0,
            "StreamUsersQueryHandler",
            "LiteBus.Commands.Abstractions.ICommandMediator");
    }

    /// <summary>
    ///     Verifies that impure dependencies on handler fields produce LB1003.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryHandlerWithImpureField_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Events.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;

                              public sealed class GetUserQueryHandler : IQueryHandler<GetUserQuery, string>
                              {
                                  private readonly IEventMediator {|#0:eventMediator|};

                                  public Task<string> HandleAsync(GetUserQuery query, CancellationToken cancellationToken = default)
                                      => Task.FromResult("user");
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<QueryHandlerImpurityAnalyzer>(
            source,
            DiagnosticDescriptors.QueryHandlerImpurity,
            0,
            "GetUserQueryHandler",
            "LiteBus.Events.Abstractions.IEventMediator");
    }

    /// <summary>
    ///     Verifies that a query handler depending on <c>ITransportPublisher</c> produces LB1003.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryHandlerWithMessageTransport_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Queries.Abstractions;
                              using LiteBus.Transport.Abstractions;

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;

                              public sealed class GetUserQueryHandler : IQueryHandler<GetUserQuery, string>
                              {
                                  public GetUserQueryHandler(ITransportPublisher {|#0:transport|})
                                  {
                                  }

                                  public Task<string> HandleAsync(GetUserQuery query, CancellationToken cancellationToken = default)
                                      => Task.FromResult("user");
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<QueryHandlerImpurityAnalyzer>(
            source,
            DiagnosticDescriptors.QueryHandlerImpurity,
            0,
            "GetUserQueryHandler",
            "LiteBus.Transport.Abstractions.ITransportPublisher");
    }

    /// <summary>
    ///     Verifies that a command handler depending on a command mediator produces no LB1003 diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CommandHandlerWithCommandMediator_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateUserCommand(string Name) : ICommand;

                              public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand>
                              {
                                  public CreateUserCommandHandler(ICommandMediator commandMediator)
                                  {
                                  }

                                  public Task HandleAsync(CreateUserCommand command, CancellationToken cancellationToken = default)
                                      => Task.CompletedTask;
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<QueryHandlerImpurityAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a plain type depending on a command mediator produces no LB1003 diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task NonHandlerWithCommandMediator_ProducesNoDiagnostic()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;

                              public sealed class CommandSenderConsumer
                              {
                                  public CommandSenderConsumer(ICommandMediator commandMediator)
                                  {
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<QueryHandlerImpurityAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a query handler depending on an interface derived from a command mediator produces LB1003.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryHandlerWithDerivedImpureDependency_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public interface IMyCommandSender : ICommandMediator
                              {
                              }

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;

                              public sealed class GetUserQueryHandler : IQueryHandler<GetUserQuery, string>
                              {
                                  public GetUserQueryHandler(IMyCommandSender {|#0:sender|})
                                  {
                                  }

                                  public Task<string> HandleAsync(GetUserQuery query, CancellationToken cancellationToken = default)
                                      => Task.FromResult("user");
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<QueryHandlerImpurityAnalyzer>(
            source,
            DiagnosticDescriptors.QueryHandlerImpurity,
            0,
            "GetUserQueryHandler",
            "LiteBus.Commands.Abstractions.ICommandMediator");
    }

    /// <summary>
    ///     Verifies that a query handler exposing an impure dependency property produces LB1003.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryHandlerWithImpureProperty_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;

                              public sealed class GetUserQueryHandler : IQueryHandler<GetUserQuery, string>
                              {
                                  public ICommandMediator {|#0:Mediator|} { get; }

                                  public Task<string> HandleAsync(GetUserQuery query, CancellationToken cancellationToken = default)
                                      => Task.FromResult("user");
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<QueryHandlerImpurityAnalyzer>(
            source,
            DiagnosticDescriptors.QueryHandlerImpurity,
            0,
            "GetUserQueryHandler",
            "LiteBus.Commands.Abstractions.ICommandMediator");
    }

    /// <summary>
    ///     Verifies that a messaging handler for an <c>IReadOnlyMessage</c> injecting <c>ICommandMediator</c> or
    ///     <c>ICommandBatchMediator</c> produces LB1003.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ReadOnlyMessageHandlerWithCommandMediator_ProducesDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record ReadEntitlementsMessage(string Id) : IReadOnlyMessage, IProducesResult<string>;

                              public sealed class ReadEntitlementsHandler : IAsyncMessageHandler<ReadEntitlementsMessage, string>
                              {
                                  public ReadEntitlementsHandler(ICommandMediator {|#0:commands|})
                                  {
                                  }

                                  public Task<string> HandleAsync(ReadEntitlementsMessage message, CancellationToken cancellationToken = default)
                                      => Task.FromResult("ok");
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<QueryHandlerImpurityAnalyzer>(
            source,
            DiagnosticDescriptors.QueryHandlerImpurity,
            0,
            "ReadEntitlementsHandler",
            "LiteBus.Commands.Abstractions.ICommandMediator");
    }

    /// <summary>
    ///     Verifies that a messaging handler for an <c>IReadOnlyMessage</c> injecting <c>IMessageMediator</c> or
    ///     <c>IQueryMediator</c> produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ReadOnlyMessageHandlerWithQueryAndMessageMediators_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Messaging.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public sealed record ReadEntitlementsMessage(string Id) : IReadOnlyMessage, IProducesResult<string>;

                              public sealed class ReadEntitlementsHandler : IAsyncMessageHandler<ReadEntitlementsMessage, string>
                              {
                                  public ReadEntitlementsHandler(IQueryMediator queries, IMessageMediator messages)
                                  {
                                  }

                                  public Task<string> HandleAsync(ReadEntitlementsMessage message, CancellationToken cancellationToken = default)
                                      => Task.FromResult("ok");
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<QueryHandlerImpurityAnalyzer>(source);
    }
}
