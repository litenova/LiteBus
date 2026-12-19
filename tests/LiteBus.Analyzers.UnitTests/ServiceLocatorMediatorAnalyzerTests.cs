using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;

namespace LiteBus.Analyzers.UnitTests;

/// <summary>
///     Tests for the <see cref="ServiceLocatorMediatorAnalyzer" /> rule (LB1035).
/// </summary>
public sealed class ServiceLocatorMediatorAnalyzerTests
{
    /// <summary>
    ///     Minimal Microsoft.Extensions.DependencyInjection and Hosting contracts compiled once for tests.
    /// </summary>
    private const string ExtensionsContractsSource = """
                                                    using System;
                                                    using System.Threading;
                                                    using System.Threading.Tasks;

                                                    namespace Microsoft.Extensions.DependencyInjection
                                                    {
                                                        public interface IServiceCollection { }

                                                        public interface IServiceScope : IDisposable
                                                        {
                                                            IServiceProvider ServiceProvider { get; }
                                                        }

                                                        public interface IServiceScopeFactory
                                                        {
                                                            IServiceScope CreateScope();
                                                        }

                                                        public readonly struct AsyncServiceScope : IServiceScope, IAsyncDisposable
                                                        {
                                                            private readonly IServiceScope _serviceScope;
                                                            public AsyncServiceScope(IServiceScope serviceScope) => _serviceScope = serviceScope;
                                                            public IServiceProvider ServiceProvider => _serviceScope.ServiceProvider;
                                                            public void Dispose() => _serviceScope.Dispose();
                                                            public ValueTask DisposeAsync() => default;
                                                        }

                                                        public static class ServiceProviderServiceExtensions
                                                        {
                                                            public static T? GetService<T>(this IServiceProvider provider) => default;
                                                            public static T GetRequiredService<T>(this IServiceProvider provider) where T : notnull => default!;
                                                            public static object GetRequiredService(this IServiceProvider provider, Type serviceType) => null!;
                                                            public static AsyncServiceScope CreateAsyncScope(this IServiceScopeFactory serviceScopeFactory)
                                                                => new(serviceScopeFactory.CreateScope());
                                                        }

                                                        public static class ServiceCollectionServiceExtensions
                                                        {
                                                            public static IServiceCollection AddScoped<TService>(this IServiceCollection services, Func<IServiceProvider, TService> factory)
                                                                where TService : class
                                                                => services;
                                                        }
                                                    }

                                                    namespace Microsoft.Extensions.Hosting
                                                    {
                                                        public interface IHostedService
                                                        {
                                                            Task StartAsync(CancellationToken cancellationToken);
                                                            Task StopAsync(CancellationToken cancellationToken);
                                                        }

                                                        public abstract class BackgroundService : IHostedService
                                                        {
                                                            public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
                                                            public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
                                                            protected abstract Task ExecuteAsync(CancellationToken stoppingToken);
                                                        }
                                                    }
                                                    """;

    private static readonly Lazy<MetadataReference> ExtensionsReference = new(() =>
        AnalyzerTest.CompileToMetadataReference("Microsoft.Extensions.Synthetic", ExtensionsContractsSource));

    /// <summary>
    ///     Verifies that calling <c>GetRequiredService&lt;ICommandMediator&gt;()</c> inside a handler produces LB1035.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task HandlerUsingGetRequiredServiceForCommandMediator_ProducesLB1035()
    {
        const string source = """
                              using System;
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using Microsoft.Extensions.DependencyInjection;

                              public sealed record CreateOrderCommand(int OrderId) : ICommand;
                              public sealed record AuditOrderCommand(int OrderId) : ICommand;

                              public sealed class CreateOrderCommandHandler : ICommandHandler<CreateOrderCommand>
                              {
                                  private readonly IServiceProvider _services;

                                  public CreateOrderCommandHandler(IServiceProvider services)
                                  {
                                      _services = services;
                                  }

                                  public Task HandleAsync(CreateOrderCommand command, CancellationToken cancellationToken = default)
                                  {
                                      var mediator = {|#0:_services.GetRequiredService<ICommandMediator>()|};
                                      return mediator.SendAsync(new AuditOrderCommand(command.OrderId), cancellationToken);
                                  }
                              }
                              """;

        return VerifyAsync(
            source,
            (DiagnosticDescriptors.ServiceLocatorMediatorResolution, 0,
                ["CreateOrderCommandHandler", "ICommandMediator", "GetRequiredService"]));
    }

    /// <summary>
    ///     Verifies that calling <c>IServiceProvider.GetService(typeof(IQueryMediator))</c> inside a handler
    ///     produces LB1035.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task HandlerUsingGetServiceTypeOfForQueryMediator_ProducesLB1035()
    {
        const string source = """
                              using System;
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Queries.Abstractions;

                              public sealed record CreateOrderCommand(int OrderId) : ICommand;

                              public sealed class CreateOrderCommandHandler : ICommandHandler<CreateOrderCommand>
                              {
                                  private readonly IServiceProvider _services;

                                  public CreateOrderCommandHandler(IServiceProvider services)
                                  {
                                      _services = services;
                                  }

                                  public Task HandleAsync(CreateOrderCommand command, CancellationToken cancellationToken = default)
                                  {
                                      _ = {|#0:_services.GetService(typeof(IQueryMediator))|};
                                      return Task.CompletedTask;
                                  }
                              }
                              """;

        return VerifyAsync(
            source,
            (DiagnosticDescriptors.ServiceLocatorMediatorResolution, 0,
                ["CreateOrderCommandHandler", "IQueryMediator", "GetService"]));
    }

    /// <summary>
    ///     Verifies that pre-handlers, post-handlers, and completion handlers resolving mediators via
    ///     <c>IServiceProvider</c> produce LB1035.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task StageHandlersResolvingMediators_ProduceLB1035()
    {
        const string source = """
                              using System;
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using LiteBus.Events.Abstractions;
                              using LiteBus.Messaging.Abstractions;
                              using Microsoft.Extensions.DependencyInjection;

                              public sealed record CreateOrderCommand(int OrderId) : ICommand;

                              public sealed class CreateOrderPreHandler : ICommandPreHandler<CreateOrderCommand>
                              {
                                  private readonly IServiceProvider _services;
                                  public CreateOrderPreHandler(IServiceProvider services) => _services = services;

                                  public Task PreHandleAsync(CreateOrderCommand message, CancellationToken cancellationToken = default)
                                  {
                                      _ = {|#0:_services.GetService<IEventMediator>()|};
                                      return Task.CompletedTask;
                                  }
                              }

                              public sealed class CreateOrderPostHandler : ICommandPostHandler<CreateOrderCommand>
                              {
                                  private readonly IServiceProvider _services;
                                  public CreateOrderPostHandler(IServiceProvider services) => _services = services;

                                  public Task PostHandleAsync(CreateOrderCommand message, object? messageResult, CancellationToken cancellationToken = default)
                                  {
                                      _ = {|#1:_services.GetRequiredService<IMessageMediator>()|};
                                      return Task.CompletedTask;
                                  }
                              }

                              public sealed class CreateOrderCompletionHandler : ICommandCompletionHandler<CreateOrderCommand>
                              {
                                  private readonly IServiceProvider _services;
                                  public CreateOrderCompletionHandler(IServiceProvider services) => _services = services;

                                  public Task HandleCompletionAsync(MessageCompletionContext<CreateOrderCommand> context, CancellationToken cancellationToken)
                                  {
                                      _ = {|#2:_services.GetRequiredService(typeof(ICommandMediator))|};
                                      return Task.CompletedTask;
                                  }
                              }
                              """;

        return VerifyAsync(
            source,
            (DiagnosticDescriptors.ServiceLocatorMediatorResolution, 0,
                ["CreateOrderPreHandler", "IEventMediator", "GetService"]),
            (DiagnosticDescriptors.ServiceLocatorMediatorResolution, 1,
                ["CreateOrderPostHandler", "IMessageMediator", "GetRequiredService"]),
            (DiagnosticDescriptors.ServiceLocatorMediatorResolution, 2,
                ["CreateOrderCompletionHandler", "ICommandMediator", "GetRequiredService"]));
    }

    /// <summary>
    ///     Verifies that an application service calling <c>GetRequiredService&lt;ICommandMediator&gt;()</c>
    ///     produces LB1035.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ApplicationServiceResolvingMediator_ProducesLB1035()
    {
        const string source = """
                              using System;
                              using LiteBus.Commands.Abstractions;
                              using Microsoft.Extensions.DependencyInjection;

                              public sealed class OrderApplicationService
                              {
                                  private readonly IServiceProvider _services;

                                  public OrderApplicationService(IServiceProvider services)
                                  {
                                      _services = services;
                                  }

                                  public ICommandMediator GetMediator()
                                      => {|#0:_services.GetRequiredService<ICommandMediator>()|};
                              }
                              """;

        return VerifyAsync(
            source,
            (DiagnosticDescriptors.ServiceLocatorMediatorResolution, 0,
                ["OrderApplicationService", "ICommandMediator", "GetRequiredService"]));
    }

    /// <summary>
    ///     Verifies that normal constructor injection of a mediator produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task NormalConstructorInjection_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;

                              public sealed record CreateOrderCommand(int OrderId) : ICommand;
                              public sealed record AuditOrderCommand(int OrderId) : ICommand;

                              public sealed class CreateOrderCommandHandler : ICommandHandler<CreateOrderCommand>
                              {
                                  private readonly ICommandMediator _commandMediator;

                                  public CreateOrderCommandHandler(ICommandMediator commandMediator)
                                  {
                                      _commandMediator = commandMediator;
                                  }

                                  public Task HandleAsync(CreateOrderCommand command, CancellationToken cancellationToken = default)
                                      => _commandMediator.SendAsync(new AuditOrderCommand(command.OrderId), cancellationToken);
                              }
                              """;

        return VerifyAsync(source);
    }

    /// <summary>
    ///     Verifies that resolving a non-mediator service from <c>IServiceProvider</c> produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task NonMediatorServiceResolution_ProducesNoDiagnostic()
    {
        const string source = """
                              using System;
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using Microsoft.Extensions.DependencyInjection;

                              public interface IClock { }
                              public sealed record CreateOrderCommand(int OrderId) : ICommand;

                              public sealed class CreateOrderCommandHandler : ICommandHandler<CreateOrderCommand>
                              {
                                  private readonly IServiceProvider _services;

                                  public CreateOrderCommandHandler(IServiceProvider services)
                                  {
                                      _services = services;
                                  }

                                  public Task HandleAsync(CreateOrderCommand command, CancellationToken cancellationToken = default)
                                  {
                                      _ = _services.GetRequiredService<IClock>();
                                      _ = _services.GetService(typeof(IClock));
                                      return Task.CompletedTask;
                                  }
                              }
                              """;

        return VerifyAsync(source);
    }

    /// <summary>
    ///     Verifies that DI registration extensions, hosting services, and test helpers produce no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task CompositionHostingAndTestHelpers_ProduceNoDiagnostic()
    {
        const string source = """
                              using System;
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using Microsoft.Extensions.DependencyInjection;
                              using Microsoft.Extensions.Hosting;

                              public sealed class OrderCoordinator
                              {
                                  public OrderCoordinator(ICommandMediator mediator) { }
                              }

                              public static class OrdersServiceCollectionExtensions
                              {
                                  public static IServiceCollection AddOrders(this IServiceCollection services)
                                  {
                                      return services.AddScoped(sp => new OrderCoordinator(sp.GetRequiredService<ICommandMediator>()));
                                  }
                              }

                              public sealed class OrdersHostedService : BackgroundService
                              {
                                  private readonly IServiceProvider _services;
                                  public OrdersHostedService(IServiceProvider services) => _services = services;

                                  protected override Task ExecuteAsync(CancellationToken stoppingToken)
                                  {
                                      _ = _services.GetService<ICommandMediator>();
                                      return Task.CompletedTask;
                                  }
                              }

                              public static class MediatorTestHelper
                              {
                                  public static ICommandMediator Resolve(IServiceProvider services)
                                      => services.GetRequiredService<ICommandMediator>();
                              }
                              """;

        return VerifyAsync(source);
    }

    /// <summary>
    ///     Verifies that a scope-runner helper inside a <c>*.Platform</c> assembly resolving a mediator on a fresh
    ///     scope produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task PlatformAssemblyScopeRunner_ProducesNoDiagnostic()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using LiteBus.Commands.Abstractions;
                              using Microsoft.Extensions.DependencyInjection;

                              namespace Orders.Platform.Persistence.Scheduling
                              {
                                  public sealed record ProcessOrderCommand(int OrderId) : ICommand;

                                  internal sealed class ScopedRecordWork
                                  {
                                      private readonly IServiceScopeFactory _scopes;

                                      public ScopedRecordWork(IServiceScopeFactory scopes) => _scopes = scopes;

                                      public async Task TryRunAsync(ProcessOrderCommand command, CancellationToken cancellationToken)
                                      {
                                          await using var scope = _scopes.CreateAsyncScope();
                                          var commands = scope.ServiceProvider.GetRequiredService<ICommandMediator>();
                                          await commands.SendAsync(command, cancellationToken);
                                      }
                                  }
                              }

                              namespace Orders.Scheduling
                              {
                                  internal sealed class AssemblyMatchedScopeRunner
                                  {
                                      private readonly IServiceScopeFactory _scopes;

                                      public AssemblyMatchedScopeRunner(IServiceScopeFactory scopes) => _scopes = scopes;

                                      public async Task RunAsync(Orders.Platform.Persistence.Scheduling.ProcessOrderCommand command, CancellationToken cancellationToken)
                                      {
                                          await using var scope = _scopes.CreateAsyncScope();
                                          var commands = scope.ServiceProvider.GetRequiredService<ICommandMediator>();
                                          await commands.SendAsync(command, cancellationToken);
                                      }
                                  }
                              }
                              """;

        return VerifyWithAssemblyNameAsync("Orders.Platform", source);
    }

    /// <summary>
    ///     Verifies that an infrastructure namespace helper inside a module assembly produces no diagnostic, while a
    ///     module application job or handler in a platform assembly still produces LB1035.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public async Task InfrastructureNamespaceExempted_ModuleApplicationAndHandlersStillProduceLB1035()
    {
        const string infrastructureSource = """
                                            using System;
                                            using System.Threading;
                                            using System.Threading.Tasks;
                                            using LiteBus.Commands.Abstractions;
                                            using Microsoft.Extensions.DependencyInjection;

                                            namespace Orders.Identity.Infrastructure.Pipeline
                                            {
                                                public sealed record CompleteSignInCommand(string Subject) : ICommand;

                                                internal static class CompleteSignInTicketHelper
                                                {
                                                    internal static Task OnTicketReceivedAsync(IServiceProvider requestServices, CancellationToken cancellationToken)
                                                    {
                                                        var commands = requestServices.GetRequiredService<ICommandMediator>();
                                                        return commands.SendAsync(new CompleteSignInCommand("sub-1"), cancellationToken);
                                                    }
                                                }
                                            }
                                            """;

        await VerifyWithAssemblyNameAsync("Orders.Identity", infrastructureSource);

        const string moduleApplicationSource = """
                                               using System.Threading;
                                               using System.Threading.Tasks;
                                               using LiteBus.Commands.Abstractions;
                                               using Microsoft.Extensions.DependencyInjection;

                                               namespace Orders.Marketing.Application.Jobs
                                               {
                                                   public sealed record SendDigestCommand(int Week) : ICommand;

                                                   internal sealed class SendDigestRunner
                                                   {
                                                       private readonly IServiceScopeFactory _scopes;
                                                       public SendDigestRunner(IServiceScopeFactory scopes) => _scopes = scopes;

                                                       public async Task RunAsync(CancellationToken cancellationToken)
                                                       {
                                                           await using var scope = _scopes.CreateAsyncScope();
                                                           var commands = {|#0:scope.ServiceProvider.GetRequiredService<ICommandMediator>()|};
                                                           await commands.SendAsync(new SendDigestCommand(1), cancellationToken);
                                                       }
                                                   }
                                               }
                                               """;

        await VerifyWithAssemblyNameAsync(
            "Orders.Marketing",
            moduleApplicationSource,
            (DiagnosticDescriptors.ServiceLocatorMediatorResolution, 0,
                ["SendDigestRunner", "ICommandMediator", "GetRequiredService"]));

        const string platformHandlerSource = """
                                             using System;
                                             using System.Threading;
                                             using System.Threading.Tasks;
                                             using LiteBus.Commands.Abstractions;
                                             using Microsoft.Extensions.DependencyInjection;

                                             namespace Orders.Platform.Handlers
                                             {
                                                 public sealed record PlatformAuditCommand(int Id) : ICommand;

                                                 public sealed class PlatformAuditCommandHandler : ICommandHandler<PlatformAuditCommand>
                                                 {
                                                     private readonly IServiceProvider _services;
                                                     public PlatformAuditCommandHandler(IServiceProvider services) => _services = services;

                                                     public Task HandleAsync(PlatformAuditCommand command, CancellationToken cancellationToken = default)
                                                     {
                                                         _ = {|#0:_services.GetRequiredService<ICommandMediator>()|};
                                                         return Task.CompletedTask;
                                                     }
                                                 }
                                             }
                                             """;

        await VerifyWithAssemblyNameAsync(
            "Orders.Platform",
            platformHandlerSource,
            (DiagnosticDescriptors.ServiceLocatorMediatorResolution, 0,
                ["PlatformAuditCommandHandler", "ICommandMediator", "GetRequiredService"]));
    }

    /// <summary>
    ///     Verifies that LB1035 descriptor is a warning in <c>LiteBus.Handlers</c> enabled by default.
    /// </summary>
    [Fact]
    public void Descriptor_IsWarningInHandlersCategoryAndEnabledByDefault()
    {
        Assert.Equal("LB1035", DiagnosticDescriptors.ServiceLocatorMediatorResolution.Id);
        Assert.Equal("LiteBus.Handlers", DiagnosticDescriptors.ServiceLocatorMediatorResolution.Category);
        Assert.Equal(DiagnosticSeverity.Warning, DiagnosticDescriptors.ServiceLocatorMediatorResolution.DefaultSeverity);
        Assert.True(DiagnosticDescriptors.ServiceLocatorMediatorResolution.IsEnabledByDefault);
    }

    /// <summary>
    ///     Verifies diagnostics emitted by <see cref="ServiceLocatorMediatorAnalyzer" /> for the given source.
    /// </summary>
    /// <param name="source">The source under test.</param>
    /// <param name="expectedDiagnostics">The expected diagnostics.</param>
    /// <returns>A task that completes when verification finishes.</returns>
    private static Task VerifyAsync(
        string source,
        params (DiagnosticDescriptor Descriptor, int MarkupLocation, object[] Arguments)[] expectedDiagnostics)
        => VerifyWithAssemblyNameAsync(assemblyName: null, source, expectedDiagnostics);

    /// <summary>
    ///     Verifies diagnostics emitted by <see cref="ServiceLocatorMediatorAnalyzer" /> for the given source and
    ///     optional compilation assembly name.
    /// </summary>
    /// <param name="assemblyName">The optional assembly name to assign to the test compilation.</param>
    /// <param name="source">The source under test.</param>
    /// <param name="expectedDiagnostics">The expected diagnostics.</param>
    /// <returns>A task that completes when verification finishes.</returns>
    private static Task VerifyWithAssemblyNameAsync(
        string? assemblyName,
        string source,
        params (DiagnosticDescriptor Descriptor, int MarkupLocation, object[] Arguments)[] expectedDiagnostics)
    {
        var test = new CSharpAnalyzerTest<ServiceLocatorMediatorAnalyzer, DefaultVerifier>
        {
            ReferenceAssemblies = AnalyzerTest.Net10ReferenceAssemblies,
            TestCode = source
        };

        if (assemblyName is not null)
        {
            test.SolutionTransforms.Add((solution, projectId) =>
                solution.WithProjectAssemblyName(projectId, assemblyName));
        }

        test.TestState.AdditionalReferences.Add(MetadataReference.CreateFromFile(typeof(ICommand).Assembly.Location));
        test.TestState.AdditionalReferences.Add(MetadataReference.CreateFromFile(typeof(IEvent).Assembly.Location));
        test.TestState.AdditionalReferences.Add(MetadataReference.CreateFromFile(typeof(IQuery<>).Assembly.Location));
        test.TestState.AdditionalReferences.Add(MetadataReference.CreateFromFile(typeof(HandlerPriorityAttribute).Assembly.Location));
        test.TestState.AdditionalReferences.Add(ExtensionsReference.Value);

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
