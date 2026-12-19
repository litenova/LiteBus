using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;

namespace LiteBus.Analyzers.UnitTests;

/// <summary>
///     Tests for the <see cref="ContextLoaderAnalyzer" /> rules (LB1033 and LB1034).
/// </summary>
public sealed class ContextLoaderAnalyzerTests
{
    /// <summary>
    ///     Minimal LiteBus abstractions contracts compiled into a synthetic metadata reference so tests stay
    ///     decoupled from concurrent work on the abstractions assemblies' method signatures.
    /// </summary>
    private const string ContextContractsSource = """
                                                  namespace LiteBus.Messaging.Abstractions
                                                  {
                                                      public interface IMessageContext<out TContext>
                                                      {
                                                          TContext Value { get; }
                                                      }

                                                      public interface IMessageContextLoader<in TMessage, TContext>
                                                          where TMessage : notnull
                                                      {
                                                      }

                                                      public interface IAsyncMessageHandler<in TMessage>
                                                          where TMessage : notnull
                                                      {
                                                      }

                                                      public interface IMessagePostHandler<in TMessage>
                                                          where TMessage : notnull
                                                      {
                                                      }

                                                      public interface IMessageCompletionHandler<in TMessage>
                                                          where TMessage : notnull
                                                      {
                                                      }
                                                  }

                                                  namespace LiteBus.Commands.Abstractions
                                                  {
                                                      using LiteBus.Messaging.Abstractions;

                                                      public interface ICommand { }
                                                      public interface ICommand<TResult> { }
                                                      public interface ICommandHandler<in TCommand> : IAsyncMessageHandler<TCommand> where TCommand : ICommand { }
                                                      public interface ICommandPreHandler<in TCommand> where TCommand : ICommand { }
                                                      public interface ICommandPostHandler<in TCommand> : IMessagePostHandler<TCommand> where TCommand : ICommand { }
                                                      public interface ICommandCompletionHandler<in TCommand> : IMessageCompletionHandler<TCommand> where TCommand : ICommand { }
                                                      public interface ICommandContextLoader<in TCommand, TContext> : IMessageContextLoader<TCommand, TContext> where TCommand : ICommand { }
                                                  }

                                                  namespace LiteBus.Queries.Abstractions
                                                  {
                                                      using LiteBus.Messaging.Abstractions;

                                                      public interface IQuery { }
                                                      public interface IQuery<TResult> : IQuery { }
                                                      public interface IQueryHandler<in TQuery, TResult> where TQuery : IQuery<TResult> { }
                                                      public interface IQueryContextLoader<in TQuery, TContext> : IMessageContextLoader<TQuery, TContext> where TQuery : IQuery { }
                                                  }

                                                  namespace LiteBus.Events.Abstractions
                                                  {
                                                      using LiteBus.Messaging.Abstractions;

                                                      public interface IEvent { }
                                                      public interface IEventHandler<in TEvent> where TEvent : IEvent { }
                                                      public interface IEventCompletionHandler<in TEvent> : IMessageCompletionHandler<TEvent> where TEvent : IEvent { }
                                                      public interface IEventContextLoader<in TEvent, TContext> : IMessageContextLoader<TEvent, TContext> where TEvent : IEvent { }
                                                  }

                                                  namespace LiteBus.Projections.Abstractions
                                                  {
                                                      public interface IEnrichedProjection<TReadModel, TKey, in TEvent, in TContext>
                                                          where TReadModel : class where TKey : notnull where TEvent : notnull
                                                      {
                                                      }

                                                      public interface IEnrichedStatefulProjection<TReadModel, TKey, in TEvent, in TContext>
                                                          where TReadModel : class where TKey : notnull where TEvent : notnull
                                                      {
                                                      }
                                                  }
                                                  """;

    private static readonly Lazy<MetadataReference> ContextContractsReference = new(() =>
        AnalyzerTest.CompileToMetadataReference("LiteBus.ContextContracts.Synthetic", ContextContractsSource));

    /// <summary>
    ///     Verifies that a command handler injecting <c>IMessageContext&lt;TContext&gt;</c> with no loader produces LB1033.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task HandlerInjectingContextWithoutLoader_ProducesLB1033()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record OrderContext(string CustomerId);
                              public sealed record CreateOrderCommand(int OrderId) : ICommand;

                              public sealed class CreateOrderCommandHandler : ICommandHandler<CreateOrderCommand>
                              {
                                  public CreateOrderCommandHandler(IMessageContext<OrderContext> {|#0:context|})
                                  {
                                  }
                              }
                              """;

        return VerifyAsync(
            source,
            (DiagnosticDescriptors.MissingContextLoader, 0, ["CreateOrderCommandHandler", "OrderContext", "CreateOrderCommand"]));
    }

    /// <summary>
    ///     Verifies that post-handlers and completion handlers injecting <c>IMessageContext&lt;TContext&gt;</c> with
    ///     no loader produce LB1033.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task PostAndCompletionHandlersWithoutLoader_ProduceLB1033()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Events.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record OrderContext(string CustomerId);
                              public sealed record CreateOrderCommand(int OrderId) : ICommand;
                              public sealed record OrderCreatedEvent(int OrderId) : IEvent;

                              public sealed class CreateOrderPostHandler : ICommandPostHandler<CreateOrderCommand>
                              {
                                  public CreateOrderPostHandler(IMessageContext<OrderContext> {|#0:context|})
                                  {
                                  }
                              }

                              public sealed class OrderCreatedCompletionHandler : IEventCompletionHandler<OrderCreatedEvent>
                              {
                                  public OrderCreatedCompletionHandler(IMessageContext<OrderContext> {|#1:context|})
                                  {
                                  }
                              }
                              """;

        return VerifyAsync(
            source,
            (DiagnosticDescriptors.MissingContextLoader, 0, ["CreateOrderPostHandler", "OrderContext", "CreateOrderCommand"]),
            (DiagnosticDescriptors.MissingContextLoader, 1, ["OrderCreatedCompletionHandler", "OrderContext", "OrderCreatedEvent"]));
    }

    /// <summary>
    ///     Verifies that a pre-handler injecting <c>IMessageContext&lt;TContext&gt;</c> does not produce LB1033.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task PreHandlerInjectingContext_ProducesNoDiagnostic()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record OrderContext(string CustomerId);
                              public sealed record CreateOrderCommand(int OrderId) : ICommand;

                              public sealed class CreateOrderPreHandler : ICommandPreHandler<CreateOrderCommand>
                              {
                                  public CreateOrderPreHandler(IMessageContext<OrderContext> context)
                                  {
                                  }
                              }
                              """;

        return VerifyAsync(source);
    }

    /// <summary>
    ///     Verifies that a direct loader satisfies <c>IMessageContext&lt;TContext&gt;</c> and produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task HandlerWithDirectLoader_ProducesNoDiagnostic()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Events.Abstractions;
                              using LiteBus.Messaging.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public sealed record OrderContext(string CustomerId);
                              public sealed record CreateOrderCommand(int OrderId) : ICommand;
                              public sealed record GetOrderQuery(int OrderId) : IQuery<string>;
                              public sealed record OrderCreatedEvent(int OrderId) : IEvent;

                              public sealed class CreateOrderContextLoader : ICommandContextLoader<CreateOrderCommand, OrderContext>
                              {
                              }

                              public sealed class GetOrderContextLoader : IQueryContextLoader<GetOrderQuery, OrderContext>
                              {
                              }

                              public sealed class OrderCreatedContextLoader : IEventContextLoader<OrderCreatedEvent, OrderContext>
                              {
                              }

                              public sealed class CreateOrderCommandHandler : ICommandHandler<CreateOrderCommand>
                              {
                                  public CreateOrderCommandHandler(IMessageContext<OrderContext> context)
                                  {
                                  }
                              }

                              public sealed class GetOrderQueryHandler : IQueryHandler<GetOrderQuery, string>
                              {
                                  public GetOrderQueryHandler(IMessageContext<OrderContext> context)
                                  {
                                  }
                              }

                              public sealed class OrderCreatedEventHandler : IEventHandler<OrderCreatedEvent>
                              {
                                  public OrderCreatedEventHandler(IMessageContext<OrderContext> context)
                                  {
                                  }
                              }
                              """;

        return VerifyAsync(source);
    }

    /// <summary>
    ///     Verifies that a marker-interface loader covers implementing message types and produces no LB1033.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task HandlerWithMarkerInterfaceLoader_ProducesNoDiagnostic()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public interface ISharedCommand : ICommand { }
                              public sealed record OrderContext(string CustomerId);
                              public sealed record CreateOrderCommand(int OrderId) : ISharedCommand;

                              public sealed class SharedCommandContextLoader : ICommandContextLoader<ISharedCommand, OrderContext>
                              {
                              }

                              public sealed class CreateOrderCommandHandler : ICommandHandler<CreateOrderCommand>
                              {
                                  public CreateOrderCommandHandler(IMessageContext<OrderContext> context)
                                  {
                                  }
                              }
                              """;

        return VerifyAsync(source);
    }

    /// <summary>
    ///     Verifies that a base-type loader covers derived message types and produces no LB1033.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task HandlerWithBaseTypeLoader_ProducesNoDiagnostic()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record OrderContext(string CustomerId);
                              public abstract record OrderCommandBase(int OrderId) : ICommand;
                              public sealed record UpdateOrderCommand(int OrderId) : OrderCommandBase(OrderId);

                              public sealed class BaseOrderContextLoader : IMessageContextLoader<OrderCommandBase, OrderContext>
                              {
                              }

                              public sealed class UpdateOrderCommandHandler : ICommandHandler<UpdateOrderCommand>
                              {
                                  public UpdateOrderCommandHandler(IMessageContext<OrderContext> context)
                                  {
                                  }
                              }
                              """;

        return VerifyAsync(source);
    }

    /// <summary>
    ///     Verifies that a context loader declared in a referenced assembly satisfies LB1033.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task HandlerWithReferencedAssemblyLoader_ProducesNoDiagnostic()
    {
        const string referencedSource = """
                                        using LiteBus.Commands.Abstractions;
                                        using LiteBus.Messaging.Abstractions;

                                        namespace SharedModule;

                                        public interface ISharedCommand : ICommand { }
                                        public sealed record OrderContext(string CustomerId);
                                        public sealed class SharedCommandContextLoader : ICommandContextLoader<ISharedCommand, OrderContext>
                                        {
                                        }
                                        """;

        var referencedAssembly = AnalyzerTest.CompileToMetadataReference(
            "SharedModule",
            referencedSource,
            ContextContractsReference.Value);

        const string source = """
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;
                              using SharedModule;

                              public sealed record CreateOrderCommand(int OrderId) : ISharedCommand;

                              public sealed class CreateOrderCommandHandler : ICommandHandler<CreateOrderCommand>
                              {
                                  public CreateOrderCommandHandler(IMessageContext<OrderContext> context)
                                  {
                                  }
                              }
                              """;

        return VerifyAsync(source, [referencedAssembly]);
    }

    /// <summary>
    ///     Verifies that two loaders matching the same <c>(TMessage, TContext)</c> pair requested by a handler
    ///     produce LB1034.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task TwoLoadersMatchingSameMessageAndContext_ProducesLB1034()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public interface ISharedCommand : ICommand { }
                              public sealed record OrderContext(string CustomerId);
                              public sealed record CreateOrderCommand(int OrderId) : ISharedCommand;

                              public sealed class DirectOrderContextLoader : ICommandContextLoader<CreateOrderCommand, OrderContext>
                              {
                              }

                              public sealed class SharedOrderContextLoader : ICommandContextLoader<ISharedCommand, OrderContext>
                              {
                              }

                              public sealed class CreateOrderCommandHandler : ICommandHandler<CreateOrderCommand>
                              {
                                  public CreateOrderCommandHandler(IMessageContext<OrderContext> {|#0:context|})
                                  {
                                  }
                              }
                              """;

        return VerifyAsync(
            source,
            (DiagnosticDescriptors.DuplicateContextLoader, 0,
                ["DirectOrderContextLoader", "SharedOrderContextLoader", "CreateOrderCommand", "OrderContext", "CreateOrderCommandHandler"]));
    }

    /// <summary>
    ///     Verifies that two loaders for different contexts on the same command produce no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task TwoLoadersForDifferentContexts_ProducesNoDiagnostic()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record OrderContext(string CustomerId);
                              public sealed record AuditContext(string Actor);
                              public sealed record CreateOrderCommand(int OrderId) : ICommand;

                              public sealed class OrderContextLoader : ICommandContextLoader<CreateOrderCommand, OrderContext>
                              {
                              }

                              public sealed class AuditContextLoader : ICommandContextLoader<CreateOrderCommand, AuditContext>
                              {
                              }

                              public sealed class CreateOrderCommandHandler : ICommandHandler<CreateOrderCommand>
                              {
                                  public CreateOrderCommandHandler(IMessageContext<OrderContext> context)
                                  {
                                  }
                              }
                              """;

        return VerifyAsync(source);
    }

    /// <summary>
    ///     Verifies that a private constructor injecting <c>IMessageContext&lt;TContext&gt;</c> produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task PrivateConstructor_ProducesNoDiagnostic()
    {
        const string source = """
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Messaging.Abstractions;

                              public sealed record OrderContext(string CustomerId);
                              public sealed record CreateOrderCommand(int OrderId) : ICommand;

                              public sealed class CreateOrderCommandHandler : ICommandHandler<CreateOrderCommand>
                              {
                                  public CreateOrderCommandHandler()
                                  {
                                  }

                                  private CreateOrderCommandHandler(IMessageContext<OrderContext> context)
                                  {
                                  }
                              }
                              """;

        return VerifyAsync(source);
    }

    /// <summary>
    ///     Verifies that LB1033 and LB1034 descriptors are warnings in <c>LiteBus.Handlers</c> enabled by default.
    /// </summary>
    [Fact]
    public void Descriptors_AreWarningsInHandlersCategoryAndEnabledByDefault()
    {
        Assert.Equal("LB1033", DiagnosticDescriptors.MissingContextLoader.Id);
        Assert.Equal("LiteBus.Handlers", DiagnosticDescriptors.MissingContextLoader.Category);
        Assert.Equal(DiagnosticSeverity.Warning, DiagnosticDescriptors.MissingContextLoader.DefaultSeverity);
        Assert.True(DiagnosticDescriptors.MissingContextLoader.IsEnabledByDefault);

        Assert.Equal("LB1034", DiagnosticDescriptors.DuplicateContextLoader.Id);
        Assert.Equal("LiteBus.Handlers", DiagnosticDescriptors.DuplicateContextLoader.Category);
        Assert.Equal(DiagnosticSeverity.Warning, DiagnosticDescriptors.DuplicateContextLoader.DefaultSeverity);
        Assert.True(DiagnosticDescriptors.DuplicateContextLoader.IsEnabledByDefault);
    }

    /// <summary>
    ///     Verifies that enriched stateless and stateful projections without a matching loader produce LB1033, and
    ///     stay silent once a loader covers their <c>(TEvent, TContext)</c> pair.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task EnrichedProjectionsWithoutLoader_ProduceLB1033()
    {
        const string source = """
                              using LiteBus.Events.Abstractions;
                              using LiteBus.Projections.Abstractions;

                              public sealed record SummaryRow(string Id);
                              public sealed record InvoiceIssued(string Id) : IEvent;
                              public sealed record InvoiceContext(string Customer);
                              public sealed record LedgerPosted(string Id) : IEvent;
                              public sealed record LedgerContext(string Account);

                              public sealed class {|#0:InvoiceSummaryProjection|} : IEnrichedProjection<SummaryRow, string, InvoiceIssued, InvoiceContext>
                              {
                              }

                              public sealed class {|#1:LedgerBalanceProjection|} : IEnrichedStatefulProjection<SummaryRow, string, LedgerPosted, LedgerContext>
                              {
                              }
                              """;

        return VerifyAsync(
            source,
            (DiagnosticDescriptors.MissingContextLoader, 0, ["InvoiceSummaryProjection", "InvoiceContext", "InvoiceIssued"]),
            (DiagnosticDescriptors.MissingContextLoader, 1, ["LedgerBalanceProjection", "LedgerContext", "LedgerPosted"]));
    }

    /// <summary>
    ///     Verifies that enriched projections with a matching event context loader produce no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task EnrichedProjectionsWithLoader_ProduceNoDiagnostic()
    {
        const string source = """
                              using LiteBus.Events.Abstractions;
                              using LiteBus.Projections.Abstractions;

                              public sealed record SummaryRow(string Id);
                              public sealed record InvoiceIssued(string Id) : IEvent;
                              public sealed record InvoiceContext(string Customer);

                              public sealed class InvoiceContextLoader : IEventContextLoader<InvoiceIssued, InvoiceContext>
                              {
                              }

                              public sealed class InvoiceSummaryProjection : IEnrichedProjection<SummaryRow, string, InvoiceIssued, InvoiceContext>
                              {
                              }
                              """;

        return VerifyAsync(source);
    }

    /// <summary>
    ///     Verifies diagnostics emitted by <see cref="ContextLoaderAnalyzer" /> for the given source.
    /// </summary>
    /// <param name="source">The source under test.</param>
    /// <param name="expectedDiagnostics">The expected diagnostics.</param>
    /// <returns>A task that completes when verification finishes.</returns>
    private static Task VerifyAsync(
        string source,
        params (DiagnosticDescriptor Descriptor, int MarkupLocation, object[] Arguments)[] expectedDiagnostics)
    {
        return VerifyAsync(source, [], expectedDiagnostics);
    }

    /// <summary>
    ///     Verifies diagnostics emitted by <see cref="ContextLoaderAnalyzer" /> with additional metadata references.
    /// </summary>
    /// <param name="source">The source under test.</param>
    /// <param name="extraReferences">Additional metadata references for the test compilation.</param>
    /// <param name="expectedDiagnostics">The expected diagnostics.</param>
    /// <returns>A task that completes when verification finishes.</returns>
    private static Task VerifyAsync(
        string source,
        MetadataReference[] extraReferences,
        params (DiagnosticDescriptor Descriptor, int MarkupLocation, object[] Arguments)[] expectedDiagnostics)
    {
        var test = new CSharpAnalyzerTest<ContextLoaderAnalyzer, DefaultVerifier>
        {
            ReferenceAssemblies = AnalyzerTest.Net10ReferenceAssemblies,
            TestCode = source
        };

        test.TestState.AdditionalReferences.Add(ContextContractsReference.Value);

        foreach (var reference in extraReferences)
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
}
