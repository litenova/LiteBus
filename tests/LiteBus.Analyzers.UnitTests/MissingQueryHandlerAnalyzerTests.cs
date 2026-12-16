using LiteBus.Messaging.Abstractions;
using LiteBus.Auditing.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.UnitTests;

/// <summary>
///     Tests for the <see cref="MissingQueryHandlerAnalyzer" /> rule.
/// </summary>
public sealed class MissingQueryHandlerAnalyzerTests
{
    /// <summary>
    ///     Verifies that a query with a handler produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryWithHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Queries.Abstractions;

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;

                              public sealed class GetUserQueryHandler : IQueryHandler<GetUserQuery, string>
                              {
                                  public Task<string> HandleAsync(GetUserQuery query, CancellationToken cancellationToken = default)
                                      => Task.FromResult("Ada");
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MissingQueryHandlerAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a query without a handler produces LB1009.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryWithoutHandler_ProducesDiagnostic()
    {
        const string source = """
                              using LiteBus.Queries.Abstractions;

                              public sealed record {|#0:GetUserQuery|}(int UserId) : IQuery<string>;
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<MissingQueryHandlerAnalyzer>(
            source,
            DiagnosticDescriptors.MissingQueryHandler,
            0,
            "GetUserQuery");
    }

    /// <summary>
    ///     Verifies that a stream query with a stream query handler produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task StreamQueryWithHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Collections.Generic;
                              using System.Threading;
                              using LiteBus.Queries.Abstractions;

                              public sealed record StreamUsersQuery(int PageSize) : IStreamQuery<string>;

                              public sealed class StreamUsersQueryHandler : IStreamQueryHandler<StreamUsersQuery, string>
                              {
                                  public IAsyncEnumerable<string> StreamAsync(StreamUsersQuery query, CancellationToken cancellationToken = default)
                                      => Empty();

                                  private static async IAsyncEnumerable<string> Empty()
                                  {
                                      yield break;
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MissingQueryHandlerAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a stream query without a stream query handler produces LB1009.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task StreamQueryWithoutHandler_ProducesDiagnostic()
    {
        const string source = """
                              using LiteBus.Queries.Abstractions;

                              public sealed record {|#0:StreamUsersQuery|}(int PageSize) : IStreamQuery<string>;
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<MissingQueryHandlerAnalyzer>(
            source,
            DiagnosticDescriptors.MissingQueryHandler,
            0,
            "StreamUsersQuery");
    }

    /// <summary>
    ///     Verifies that a result query covered only by an arity-2 open generic main handler produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ResultQueryWithArityTwoOpenGenericHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Queries.Abstractions;

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;

                              public sealed class AuditQueryHandler<TQuery, TResult> : IQueryHandler<TQuery, TResult>
                                  where TQuery : IQuery<TResult>
                              {
                                  public Task<TResult> HandleAsync(TQuery query, CancellationToken cancellationToken = default)
                                      => Task.FromResult<TResult>(default!);
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MissingQueryHandlerAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a query declared in a referenced assembly with a handler in the main project produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryInReferencedAssemblyWithHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Queries.Abstractions;

                              public sealed class GetUserQueryHandler : IQueryHandler<Queries.GetUserQuery, string>
                              {
                                  public Task<string> HandleAsync(Queries.GetUserQuery query, CancellationToken cancellationToken = default)
                                      => Task.FromResult("Ada");
                              }
                              """;

        const string referencedAssembly = """
                                          using LiteBus.Queries.Abstractions;

                                          namespace Queries;

                                          public sealed record GetUserQuery(int UserId) : IQuery<string>;
                                          """;

        var queriesReference = MetadataReference.CreateFromFile(typeof(IQuery<>).Assembly.Location);
        var messagingReference = MetadataReference.CreateFromFile(typeof(HandlerPriorityAttribute).Assembly.Location);
        var referencedProject = AnalyzerTest.CompileToMetadataReference(
            "QueriesAssembly",
            referencedAssembly,
            queriesReference,
            messagingReference);

        return AnalyzerTest.VerifyNoDiagnosticsWithReferencesAsync<MissingQueryHandlerAnalyzer>(
            source,
            queriesReference,
            messagingReference,
            referencedProject);
    }

    /// <summary>
    ///     Verifies that a query declared only in a referenced assembly without a handler produces no diagnostic, because candidates are scoped to the analyzed assembly.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryInReferencedAssemblyWithoutHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              public sealed class Placeholder
                              {
                              }
                              """;

        const string referencedAssembly = """
                                          using LiteBus.Queries.Abstractions;

                                          namespace Queries;

                                          public sealed record GetUserQuery(int UserId) : IQuery<string>;
                                          """;

        var queriesReference = MetadataReference.CreateFromFile(typeof(IQuery<>).Assembly.Location);
        var messagingReference = MetadataReference.CreateFromFile(typeof(HandlerPriorityAttribute).Assembly.Location);
        var referencedProject = AnalyzerTest.CompileToMetadataReference(
            "QueriesAssembly",
            referencedAssembly,
            queriesReference,
            messagingReference);

        return AnalyzerTest.VerifyNoDiagnosticsWithReferencesAsync<MissingQueryHandlerAnalyzer>(
            source,
            queriesReference,
            messagingReference,
            referencedProject);
    }

    /// <summary>
    ///     Verifies that a stream query declared in a referenced assembly with a stream handler produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task StreamQueryInReferencedAssemblyWithHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Collections.Generic;
                              using System.Threading;
                              using LiteBus.Queries.Abstractions;

                              public sealed class StreamUsersQueryHandler : IStreamQueryHandler<Queries.StreamUsersQuery, string>
                              {
                                  public IAsyncEnumerable<string> StreamAsync(Queries.StreamUsersQuery query, CancellationToken cancellationToken = default)
                                      => Empty();

                                  private static async IAsyncEnumerable<string> Empty()
                                  {
                                      yield break;
                                  }
                              }
                              """;

        const string referencedAssembly = """
                                          using LiteBus.Queries.Abstractions;

                                          namespace Queries;

                                          public sealed record StreamUsersQuery(int PageSize) : IStreamQuery<string>;
                                          """;

        var queriesReference = MetadataReference.CreateFromFile(typeof(IQuery<>).Assembly.Location);
        var messagingReference = MetadataReference.CreateFromFile(typeof(HandlerPriorityAttribute).Assembly.Location);
        var referencedProject = AnalyzerTest.CompileToMetadataReference(
            "QueriesAssembly",
            referencedAssembly,
            queriesReference,
            messagingReference);

        return AnalyzerTest.VerifyNoDiagnosticsWithReferencesAsync<MissingQueryHandlerAnalyzer>(
            source,
            queriesReference,
            messagingReference,
            referencedProject);
    }

    /// <summary>
    ///     Verifies that a stream query declared only in a referenced assembly without a handler produces no diagnostic, because candidates are scoped to the analyzed assembly.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task StreamQueryInReferencedAssemblyWithoutHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              public sealed class Placeholder
                              {
                              }
                              """;

        const string referencedAssembly = """
                                          using LiteBus.Queries.Abstractions;

                                          namespace Queries;

                                          public sealed record StreamUsersQuery(int PageSize) : IStreamQuery<string>;
                                          """;

        var queriesReference = MetadataReference.CreateFromFile(typeof(IQuery<>).Assembly.Location);
        var messagingReference = MetadataReference.CreateFromFile(typeof(HandlerPriorityAttribute).Assembly.Location);
        var referencedProject = AnalyzerTest.CompileToMetadataReference(
            "QueriesAssembly",
            referencedAssembly,
            queriesReference,
            messagingReference);

        return AnalyzerTest.VerifyNoDiagnosticsWithReferencesAsync<MissingQueryHandlerAnalyzer>(
            source,
            queriesReference,
            messagingReference,
            referencedProject);
    }

    /// <summary>
    ///     Verifies that a query without a handler in an assembly that names another registering assembly produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryInAssemblyNamingAnotherAssembly_ProducesNoDiagnostic()
    {
        const string source = """
                              using LiteBus.Messaging.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              [assembly: MessageContractsRegisteredIn("LedgerModule")]

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MissingQueryHandlerAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a query without a handler in an assembly that names its own compilation still produces LB1009.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryInAssemblyNamingCurrentCompilation_ProducesDiagnostic()
    {
        const string source = """
                              using LiteBus.Messaging.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              [assembly: MessageContractsRegisteredIn("TestProject")]

                              public sealed record {|#0:GetUserQuery|}(int UserId) : IQuery<string>;
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<MissingQueryHandlerAnalyzer>(
            source,
            DiagnosticDescriptors.MissingQueryHandler,
            0,
            "GetUserQuery");
    }

    /// <summary>
    ///     Verifies that a stream query without a handler in an assembly that names another registering assembly produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task StreamQueryInAssemblyNamingAnotherAssembly_ProducesNoDiagnostic()
    {
        const string source = """
                              using LiteBus.Messaging.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              [assembly: MessageContractsRegisteredIn("LedgerModule")]

                              public sealed record StreamUsersQuery(int PageSize) : IStreamQuery<string>;
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MissingQueryHandlerAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a stream query without a handler in an assembly that names its own compilation still produces LB1009.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task StreamQueryInAssemblyNamingCurrentCompilation_ProducesDiagnostic()
    {
        const string source = """
                              using LiteBus.Messaging.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              [assembly: MessageContractsRegisteredIn("TestProject")]

                              public sealed record {|#0:StreamUsersQuery|}(int PageSize) : IStreamQuery<string>;
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<MissingQueryHandlerAnalyzer>(
            source,
            DiagnosticDescriptors.MissingQueryHandler,
            0,
            "StreamUsersQuery");
    }

    /// <summary>
    ///     Verifies that a referenced query covered only by a referenced open generic handler produces no diagnostic
    ///     on the referenced pass, which reads the same collector after the source pass has already run.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ReferencedQueryCoveredByReferencedOpenGenericHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              public sealed class Placeholder
                              {
                              }
                              """;

        const string contractsSource = """
                                       using LiteBus.Messaging.Abstractions;
                                       using LiteBus.Queries.Abstractions;

                                       [assembly: MessageContractsRegisteredIn("TestProject")]

                                       public sealed record GetUserQuery(int UserId) : IQuery<string>;
                                       """;

        const string handlersSource = """
                                      using System.Threading;
                                      using System.Threading.Tasks;
                                      using LiteBus.Queries.Abstractions;

                                      public sealed class AuditQueryHandler<TQuery, TResult> : IQueryHandler<TQuery, TResult>
                                          where TQuery : IQuery<TResult>
                                      {
                                          public Task<TResult> HandleAsync(TQuery query, CancellationToken cancellationToken = default)
                                              => Task.FromResult<TResult>(default!);
                                      }
                                      """;

        var queriesReference = MetadataReference.CreateFromFile(typeof(IQuery<>).Assembly.Location);
        var messagingReference = MetadataReference.CreateFromFile(typeof(HandlerPriorityAttribute).Assembly.Location);
        var contractsReference = AnalyzerTest.CompileToMetadataReference(
            "ContractsAssembly",
            contractsSource,
            queriesReference,
            messagingReference);
        var handlersReference = AnalyzerTest.CompileToMetadataReference(
            "HandlersAssembly",
            handlersSource,
            queriesReference,
            messagingReference);

        return AnalyzerTest.VerifyNoDiagnosticsWithReferencesAsync<MissingQueryHandlerAnalyzer>(
            source,
            queriesReference,
            messagingReference,
            contractsReference,
            handlersReference);
    }

    /// <summary>
    ///     Verifies that when two queries share a compilation and only one has a handler, LB1009 is reported only for the unhandled query.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task TwoQueriesOneHandled_ProducesDiagnosticOnlyForUnhandledQuery()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Queries.Abstractions;

                              public sealed record GetUserQuery(int UserId) : IQuery<string>;

                              public sealed class GetUserQueryHandler : IQueryHandler<GetUserQuery, string>
                              {
                                  public Task<string> HandleAsync(GetUserQuery query, CancellationToken cancellationToken = default)
                                      => Task.FromResult("Ada");
                              }

                              public sealed record {|#0:GetTeamQuery|}(int TeamId) : IQuery<string>;
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<MissingQueryHandlerAnalyzer>(
            source,
            DiagnosticDescriptors.MissingQueryHandler,
            0,
            "GetTeamQuery");
    }

    /// <summary>
    ///     Verifies that a query and a stream query without handlers in one compilation each produce LB1009.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryAndStreamQueryWithoutHandlers_ProduceTwoDiagnostics()
    {
        const string source = """
                              using LiteBus.Queries.Abstractions;

                              public sealed record {|#0:GetUserQuery|}(int UserId) : IQuery<string>;

                              public sealed record {|#1:StreamUsersQuery|}(int PageSize) : IStreamQuery<string>;
                              """;

        return AnalyzerTest.VerifyDiagnosticsAsync<MissingQueryHandlerAnalyzer>(
            source,
            (DiagnosticDescriptors.MissingQueryHandler, 0, new object[] { "GetUserQuery" }),
            (DiagnosticDescriptors.MissingQueryHandler, 1, new object[] { "StreamUsersQuery" }));
    }

    /// <summary>
    ///     Verifies that a query covered by a handler for an interface it implements produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task QueryCoveredByInterfaceHandler_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Queries.Abstractions;

                              public interface IContractQuery : IQuery<string>
                              {
                              }

                              public sealed record GetUserQuery(int UserId) : IContractQuery;

                              public sealed class GetUserQueryHandler : IQueryHandler<IContractQuery, string>
                              {
                                  public Task<string> HandleAsync(IContractQuery query, CancellationToken cancellationToken = default)
                                      => Task.FromResult("Ada");
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<MissingQueryHandlerAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a stream query in a referenced assembly naming the analyzed compilation, with its handler in another referenced assembly, produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ReferencedStreamQueryNamingCurrentWithHandlerInReferencedAssembly_ProducesNoDiagnostic()
    {
        const string source = """
                              public sealed class Placeholder
                              {
                              }
                              """;

        const string contractsSource = """
                                       using LiteBus.Messaging.Abstractions;
                                       using LiteBus.Queries.Abstractions;

                                       [assembly: MessageContractsRegisteredIn("TestProject")]

                                       namespace Contracts;

                                       public sealed record StreamUsersQuery(int PageSize) : IStreamQuery<string>;
                                       """;

        const string handlersSource = """
                                      using System.Collections.Generic;
                                      using System.Threading;
                                      using Contracts;
                                      using LiteBus.Queries.Abstractions;

                                      namespace Handlers;

                                      public sealed class StreamUsersQueryHandler : IStreamQueryHandler<StreamUsersQuery, string>
                                      {
                                          public IAsyncEnumerable<string> StreamAsync(StreamUsersQuery query, CancellationToken cancellationToken = default)
                                              => Empty();

                                          private static async IAsyncEnumerable<string> Empty()
                                          {
                                              yield break;
                                          }
                                      }
                                      """;

        var queriesReference = MetadataReference.CreateFromFile(typeof(IQuery<>).Assembly.Location);
        var messagingReference = MetadataReference.CreateFromFile(typeof(HandlerPriorityAttribute).Assembly.Location);
        var contractsProject = AnalyzerTest.CompileToMetadataReference(
            "ContractsAssembly",
            contractsSource,
            queriesReference,
            messagingReference);
        var handlersProject = AnalyzerTest.CompileToMetadataReference(
            "HandlersAssembly",
            handlersSource,
            queriesReference,
            messagingReference,
            contractsProject);

        return AnalyzerTest.VerifyNoDiagnosticsWithReferencesAsync<MissingQueryHandlerAnalyzer>(
            source,
            queriesReference,
            messagingReference,
            contractsProject,
            handlersProject);
    }
}
