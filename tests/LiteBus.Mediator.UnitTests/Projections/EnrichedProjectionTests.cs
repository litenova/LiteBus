using System.Collections;
using LiteBus.Events;
using LiteBus.Events.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.ContextLoading;
using LiteBus.Outbox.Abstractions;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Mediator.UnitTests.Projections;

/// <summary>
///     Verifies enriched stateless and stateful projections, their registration, context-loader wiring,
///     and fail-loud diagnostics when a required context loader is missing.
/// </summary>
[Collection("Sequential")]
public sealed class EnrichedProjectionTests : LiteBusTestBase
{
    [Fact]
    public async Task PublishAsync_WithEnrichedStatelessProjection_ShouldLoadContextAndSaveReadModel()
    {
        var recorder = new List<string>();
        var services = new ServiceCollection();
        services.AddSingleton(recorder);

        var provider = services
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddEvents(events =>
                {
                    events.Register<EnrichedInvoiceIssued>();
                    events.Register<EnrichedInvoiceContextLoader>();
                });
                registry.AddProjections(projections =>
                {
                    projections.UseInMemoryStorage();
                    projections.RegisterEnrichedStateless<
                        EnrichedInvoiceSummaryProjection,
                        EnrichedInvoiceSummaryRow,
                        string,
                        EnrichedInvoiceIssued,
                        EnrichedInvoiceContext>("enriched.invoice-summary");
                });
            })
            .BuildServiceProvider();

        var mediator = provider.GetRequiredService<IEventMediator>();
        var firstEnvelope = Guid.NewGuid();

        await mediator.PublishAsync(
            new EnrichedInvoiceIssued("inv-1", "cust-42", 125m),
            EventSettingsWithEnvelope(firstEnvelope)).ConfigureAwait(false);

        recorder.Should().Equal("loader:inv-1", "project:inv-1:Acme Corp");

        var store = provider.GetRequiredService<InMemoryProjectionStore>();
        store.Load<EnrichedInvoiceSummaryRow, string>("inv-1")
            .Should().Be(new EnrichedInvoiceSummaryRow("inv-1", "cust-42", "Acme Corp", 125m));

        // Redelivering the same event identifier is deduplicated without overwriting or duplicating work.
        await mediator.PublishAsync(
            new EnrichedInvoiceIssued("inv-1", "cust-42", 125m),
            EventSettingsWithEnvelope(firstEnvelope)).ConfigureAwait(false);

        store.Snapshot<EnrichedInvoiceSummaryRow, string>().Should().ContainSingle();
    }

    [Fact]
    public async Task PublishAsync_WithEnrichedStatefulProjection_ShouldUpdateAndDeleteUsingLoadedContext()
    {
        var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddEvents(events =>
                {
                    events.Register<EnrichedLedgerEntryPosted>();
                    events.Register<EnrichedLedgerAccountLoader>();
                });
                registry.AddProjections(projections =>
                {
                    projections.UseInMemoryStorage();
                    projections.RegisterEnrichedStateful<
                        EnrichedAccountBalanceProjection,
                        EnrichedAccountBalanceRow,
                        string,
                        EnrichedLedgerEntryPosted,
                        EnrichedLedgerAccountContext>("enriched.account-balance");
                });
            })
            .BuildServiceProvider();

        var mediator = provider.GetRequiredService<IEventMediator>();
        var store = provider.GetRequiredService<InMemoryProjectionStore>();

        await mediator.PublishAsync(
            new EnrichedLedgerEntryPosted("entry-1", 100m, CloseAccount: false),
            EventSettingsWithEnvelope(Guid.NewGuid())).ConfigureAwait(false);

        store.Load<EnrichedAccountBalanceRow, string>("acct-99")
            .Should().Be(new EnrichedAccountBalanceRow("acct-99", "Operating", 100m));

        await mediator.PublishAsync(
            new EnrichedLedgerEntryPosted("entry-2", 40m, CloseAccount: false),
            EventSettingsWithEnvelope(Guid.NewGuid())).ConfigureAwait(false);

        store.Load<EnrichedAccountBalanceRow, string>("acct-99")
            .Should().Be(new EnrichedAccountBalanceRow("acct-99", "Operating", 140m));

        await mediator.PublishAsync(
            new EnrichedLedgerEntryPosted("entry-3", 0m, CloseAccount: true),
            EventSettingsWithEnvelope(Guid.NewGuid())).ConfigureAwait(false);

        store.Load<EnrichedAccountBalanceRow, string>("acct-99").Should().BeNull();
    }

    [Fact]
    public void AddLiteBus_WithEnrichedStatelessProjectionAndMissingContextLoader_ShouldFailComposition()
    {
        var services = new ServiceCollection();

        var act = () => services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });
            registry.AddEvents(events => events.Register<EnrichedInvoiceIssued>());
            registry.AddProjections(projections =>
            {
                projections.UseInMemoryStorage();
                projections.RegisterEnrichedStateless<
                    EnrichedInvoiceSummaryProjection,
                    EnrichedInvoiceSummaryRow,
                    string,
                    EnrichedInvoiceIssued,
                    EnrichedInvoiceContext>("enriched.invoice-summary");
            });
        });

        act.Should().Throw<PipelineContractException>()
            .WithMessage("*EnrichedStatelessProjectionHandler*EnrichedInvoiceIssued*IMessageContext*EnrichedInvoiceContext*");
    }

    [Fact]
    public void AddLiteBus_WithEnrichedStatefulProjectionAndMissingContextLoader_ShouldFailComposition()
    {
        var services = new ServiceCollection();

        var act = () => services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });
            registry.AddEvents(events => events.Register<EnrichedLedgerEntryPosted>());
            registry.AddProjections(projections =>
            {
                projections.UseInMemoryStorage();
                projections.RegisterEnrichedStateful<
                    EnrichedAccountBalanceProjection,
                    EnrichedAccountBalanceRow,
                    string,
                    EnrichedLedgerEntryPosted,
                    EnrichedLedgerAccountContext>("enriched.account-balance");
            });
        });

        act.Should().Throw<PipelineContractException>()
            .WithMessage("*EnrichedStatefulProjectionHandler*EnrichedLedgerEntryPosted*IMessageContext*EnrichedLedgerAccountContext*");
    }

    [Fact]
    public async Task EnrichedStatelessHandler_WhenContextWasNotLoaded_ShouldThrowInvalidOperationException()
    {
        var executionContext = new EnrichedFakeExecutionContext();
        var projection = new EnrichedInvoiceSummaryProjection([]);
        var registry = new ProjectionRegistry().Register(new ProjectionDescriptor(
            "enriched.invoice-summary",
            typeof(EnrichedInvoiceSummaryRow),
            typeof(string),
            typeof(EnrichedInvoiceIssued),
            typeof(EnrichedInvoiceSummaryProjection),
            isStateful: false,
            "enriched.invoice-summary",
            dispatchImmediately: false,
            eventIdSelector: message => ((EnrichedInvoiceIssued) message).InvoiceId,
            contextType: typeof(EnrichedInvoiceContext)));

        var handler = new EnrichedStatelessProjectionHandler<
            EnrichedInvoiceSummaryRow,
            string,
            EnrichedInvoiceIssued,
            EnrichedInvoiceContext>(
            projection,
            new MessageContext<EnrichedInvoiceContext>(executionContext),
            new InMemoryProjectionRunner(new InMemoryProjectionStore()),
            executionContext,
            registry);

        var act = () => handler.HandleAsync(new EnrichedInvoiceIssued("inv-1", "cust-1", 10m));

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*EnrichedInvoiceContext*").ConfigureAwait(false);
    }

    [Fact]
    public async Task EnrichedStatefulHandler_WhenContextWasNotLoaded_ShouldThrowInvalidOperationException()
    {
        var executionContext = new EnrichedFakeExecutionContext();
        var projection = new EnrichedAccountBalanceProjection();
        var registry = new ProjectionRegistry().Register(new ProjectionDescriptor(
            "enriched.account-balance",
            typeof(EnrichedAccountBalanceRow),
            typeof(string),
            typeof(EnrichedLedgerEntryPosted),
            typeof(EnrichedAccountBalanceProjection),
            isStateful: true,
            "enriched.account-balance",
            dispatchImmediately: false,
            eventIdSelector: message => ((EnrichedLedgerEntryPosted) message).EntryId,
            contextType: typeof(EnrichedLedgerAccountContext)));

        var handler = new EnrichedStatefulProjectionHandler<
            EnrichedAccountBalanceRow,
            string,
            EnrichedLedgerEntryPosted,
            EnrichedLedgerAccountContext>(
            projection,
            new MessageContext<EnrichedLedgerAccountContext>(executionContext),
            new InMemoryProjectionRunner(new InMemoryProjectionStore()),
            executionContext,
            registry);

        var act = () => handler.HandleAsync(new EnrichedLedgerEntryPosted("entry-1", 50m, CloseAccount: false));

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*EnrichedLedgerAccountContext*").ConfigureAwait(false);
    }

    [Fact]
    public void RegisterFromAssembly_WithEnrichedProjections_ShouldDiscoverBothKindsAndWireHandlers()
    {
        var module = new ProjectionModule(configure =>
        {
            configure.UseInMemoryStorage();
            configure.RegisterFromAssembly(typeof(EnrichedProjectionTests).Assembly);
        });

        var configuration = new RecordingModuleConfiguration();
        var children = new List<IModule>();
        module.DeclareChildren(children.Add);

        foreach (var child in children)
        {
            child.Build(configuration);
        }

        module.Build(configuration);

        var registry = configuration.Registry.Descriptors
            .Select(descriptor => descriptor.Instance)
            .OfType<IProjectionRegistry>()
            .Distinct()
            .Should().ContainSingle().Subject;

        var statelessDescriptor = registry.Find("enriched.invoice-summary");
        statelessDescriptor.Should().NotBeNull();
        statelessDescriptor!.IsStateful.Should().BeFalse();
        statelessDescriptor.ContextType.Should().Be<EnrichedInvoiceContext>();
        statelessDescriptor.DispatchImmediately.Should().BeTrue();

        var statefulDescriptor = registry.Find("EnrichedAccountBalanceProjection");
        statefulDescriptor.Should().NotBeNull();
        statefulDescriptor!.IsStateful.Should().BeTrue();
        statefulDescriptor.ContextType.Should().Be<EnrichedLedgerAccountContext>();

        configuration.TryGetContext<IMessageRegistry>(out var messageRegistry).Should().BeTrue();
        var invoiceDescriptor = messageRegistry!.Find(typeof(EnrichedInvoiceIssued));
        invoiceDescriptor.Should().NotBeNull();
        invoiceDescriptor!.Handlers.Select(handler => handler.HandlerType)
            .Should().Contain(typeof(EnrichedStatelessProjectionHandler<
                EnrichedInvoiceSummaryRow,
                string,
                EnrichedInvoiceIssued,
                EnrichedInvoiceContext>));

        var ledgerDescriptor = messageRegistry.Find(typeof(EnrichedLedgerEntryPosted));
        ledgerDescriptor.Should().NotBeNull();
        ledgerDescriptor!.Handlers.Select(handler => handler.HandlerType)
            .Should().Contain(typeof(EnrichedStatefulProjectionHandler<
                EnrichedAccountBalanceRow,
                string,
                EnrichedLedgerEntryPosted,
                EnrichedLedgerAccountContext>));

        var data = ((ProjectionRegistry) registry).GetData()
            .Should().BeOfType<SortedDictionary<string, object?>>().Subject;
        var entries = data["projections"]
            .Should().BeAssignableTo<IReadOnlyList<SortedDictionary<string, object?>>>().Subject;
        var invoiceEntry = entries.Single(entry => entry["name"] as string == "enriched.invoice-summary");
        invoiceEntry["contextType"].Should().Be(typeof(EnrichedInvoiceContext).FullName);
    }

    private static EventMediationSettings EventSettingsWithEnvelope(Guid envelopeId)
    {
        var cause = new MediationCause(envelopeId.ToString("D"), envelopeId.ToString("D"), MediationCauseSource.Outbox);
        var dispatch = new OutboxDispatchContext(
            envelopeId,
            "enriched.event",
            1,
            cause,
            ExecutionIdentity.Anonymous,
            OutboxDispatchKind.Background);

        return new EventMediationSettings
        {
            Cause = cause,
            Items = new Dictionary<string, object> { [OutboxDispatchContext.MediationItemsKey] = dispatch },
        };
    }

    private sealed record EnrichedInvoiceIssued(string InvoiceId, string CustomerId, decimal Amount) : IEvent;

    private sealed record EnrichedInvoiceContext(string CustomerName);

    private sealed record EnrichedInvoiceSummaryRow(string InvoiceId, string CustomerId, string CustomerName, decimal Amount);

    private sealed record EnrichedLedgerEntryPosted(string EntryId, decimal Amount, bool CloseAccount) : IEvent;

    private sealed record EnrichedLedgerAccountContext(string AccountId, string AccountTitle);

    private sealed record EnrichedAccountBalanceRow(string AccountId, string AccountTitle, decimal Balance);

    private sealed class EnrichedInvoiceContextLoader : IEventContextLoader<EnrichedInvoiceIssued, EnrichedInvoiceContext>
    {
        private readonly List<string> _recorder;

        public EnrichedInvoiceContextLoader(List<string> recorder)
        {
            _recorder = recorder;
        }

        public Task<EnrichedInvoiceContext> LoadAsync(EnrichedInvoiceIssued message, CancellationToken cancellationToken = default)
        {
            _recorder.Add($"loader:{message.InvoiceId}");
            return Task.FromResult(new EnrichedInvoiceContext("Acme Corp"));
        }
    }

    [SubscriberName("enriched.invoice-summary")]
    [DispatchImmediately]
    private sealed class EnrichedInvoiceSummaryProjection
        : IEnrichedProjection<EnrichedInvoiceSummaryRow, string, EnrichedInvoiceIssued, EnrichedInvoiceContext>
    {
        private readonly List<string> _recorder;

        public EnrichedInvoiceSummaryProjection(List<string> recorder)
        {
            _recorder = recorder;
        }

        public IReadOnlyList<ProjectionWrite<EnrichedInvoiceSummaryRow, string>> Project(
            EnrichedInvoiceIssued message,
            EnrichedInvoiceContext context)
        {
            _recorder.Add($"project:{message.InvoiceId}:{context.CustomerName}");

            return
            [
                new ProjectionWrite<EnrichedInvoiceSummaryRow, string>.Upsert(
                    message.InvoiceId,
                    new EnrichedInvoiceSummaryRow(message.InvoiceId, message.CustomerId, context.CustomerName, message.Amount)),
            ];
        }
    }

    private sealed class EnrichedLedgerAccountLoader : IEventContextLoader<EnrichedLedgerEntryPosted, EnrichedLedgerAccountContext>
    {
        public Task<EnrichedLedgerAccountContext> LoadAsync(EnrichedLedgerEntryPosted message, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new EnrichedLedgerAccountContext("acct-99", "Operating"));
        }
    }

    private sealed class EnrichedAccountBalanceProjection
        : IEnrichedStatefulProjection<EnrichedAccountBalanceRow, string, EnrichedLedgerEntryPosted, EnrichedLedgerAccountContext>
    {
        public IReadOnlyList<string> KeysFor(EnrichedLedgerEntryPosted message, EnrichedLedgerAccountContext context)
        {
            return [context.AccountId];
        }

        public EnrichedAccountBalanceRow? Apply(
            string key,
            EnrichedAccountBalanceRow? current,
            EnrichedLedgerEntryPosted message,
            EnrichedLedgerAccountContext context)
        {
            if (message.CloseAccount)
            {
                return null;
            }

            return new EnrichedAccountBalanceRow(
                key,
                context.AccountTitle,
                (current?.Balance ?? 0m) + message.Amount);
        }
    }

    private sealed class EnrichedFakeExecutionContext : IExecutionContext
    {
        public CancellationToken CancellationToken => CancellationToken.None;

        public DateTimeOffset HandledAt => DateTimeOffset.UnixEpoch;

        public IDictionary<string, object> Items { get; } = new Dictionary<string, object>();

        public IHandleContextData Data { get; } = new HandleContextData();

        public IReadOnlyCollection<string> Tags { get; } = [];

        public object? MessageResult { get; set; }

        public bool PostHandlersSuppressed => false;

        public MediationCause? Cause => null;

        public void SuppressPostHandlers()
        {
        }
    }

    private sealed class RecordingDependencyRegistry : IDependencyRegistry
    {
        private readonly List<DependencyDescriptor> _descriptors = [];

        public IReadOnlyList<DependencyDescriptor> Descriptors => _descriptors;

        public int Count => _descriptors.Count;

        public void Register(DependencyDescriptor descriptor)
        {
            _descriptors.Add(descriptor);
        }

        public void RegisterCollection(DependencyDescriptor descriptor)
        {
            _descriptors.Add(descriptor);
        }

        public IEnumerator<DependencyDescriptor> GetEnumerator()
        {
            return _descriptors.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

    private sealed class RecordingModuleConfiguration : IModuleConfiguration
    {
        private readonly Dictionary<Type, object> _contexts = new();

        public RecordingModuleConfiguration()
        {
            Registry = new RecordingDependencyRegistry();
        }

        public RecordingDependencyRegistry Registry { get; }

        public IDependencyRegistry DependencyRegistry => Registry;

        public IReadOnlyList<Type> StartupTasks => [];

        public IReadOnlyList<Type> BackgroundServices => [];

        public IReadOnlyList<DiagnosticCheckDescriptor> DiagnosticChecks => [];

        public IReadOnlyList<Action> CompositionValidations => [];

        public void RegisterStartupTask(Type implementationType)
        {
        }

        public void RegisterBackgroundService(Type implementationType)
        {
        }

        public void RegisterDiagnosticCheck(Type implementationType, string name)
        {
        }

        public void RegisterCompositionValidation(Action validate)
        {
        }

        public T GetContext<T>() where T : class
        {
            return (T) _contexts[typeof(T)];
        }

        public void SetContext<T>(T context) where T : class
        {
            _contexts[typeof(T)] = context;
        }

        public bool TryGetContext<T>(out T? context) where T : class
        {
            if (_contexts.TryGetValue(typeof(T), out var value))
            {
                context = (T) value;
                return true;
            }

            context = null;
            return false;
        }

        public T GetOrCreateContext<T>(Func<T> factory) where T : class
        {
            if (_contexts.TryGetValue(typeof(T), out var value))
            {
                return (T) value;
            }

            var created = factory();
            _contexts[typeof(T)] = created;
            return created;
        }
    }
}
