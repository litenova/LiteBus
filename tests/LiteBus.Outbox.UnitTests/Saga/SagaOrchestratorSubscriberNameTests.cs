using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Events;
using LiteBus.Events.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Registry;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Dispatch.InProcess;
using LiteBus.Outbox.Storage.InMemory;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Orchestration;
using LiteBus.Saga.OutboxIntegration;
using LiteBus.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Outbox.UnitTests.Saga;

/// <summary>
///     Verifies the framework-owned saga orchestrator handlers carry stable subscriber names: the trigger handler is
///     named from its saga definition identifier and the shared wakeup handler carries the wakeup name, while an
///     application handler without the attribute keeps no name.
/// </summary>
[Collection("Sequential")]
public sealed class SagaOrchestratorSubscriberNameTests : LiteBusTestBase
{
    /// <summary>
    ///     Verifies the composed trigger handler carries the definition-derived name and the wakeup handler carries
    ///     the shared wakeup name.
    /// </summary>
    [Fact]
    public void ComposedOrchestrator_WhenEnabled_ShouldNameTriggerAndWakeupHandlers()
    {
        var provider = BuildComposition();

        var reader = provider.GetRequiredService<IMessageReader>();

        var trigger = reader.Handlers.Single(handler =>
            handler.HandlerType == typeof(SagaOrchestratorTriggerHandler<BranchState, CloseBranch>));

        trigger.SubscriberName.Should().Be("litebus.saga.library.close-branch");

        var wakeup = reader.Handlers.Single(handler =>
            handler.HandlerType == typeof(SagaOrchestratorWakeupHandler));

        wakeup.SubscriberName.Should().Be("litebus.saga-orchestrator-wakeup");
    }

    /// <summary>
    ///     Verifies two trigger handlers closed over the same trigger type carry distinct definition-derived names.
    /// </summary>
    /// <remarks>
    ///     A full composition rejects one trigger message shared by two saga definitions at business-key
    ///     correlation, so this pins the naming property at the registry: the name follows the saga definition
    ///     identifier, never the trigger type.
    /// </remarks>
    [Fact]
    public void TwoTriggerHandlers_SharingOneTriggerType_ShouldCarryDistinctSubscriberNames()
    {
        var registry = MessageRegistryFactory.Create();

        registry.Register(
            typeof(SagaOrchestratorTriggerHandler<FirstBranchState, SharedBranchTrigger>),
            "litebus.saga.first-workflow");
        registry.Register(
            typeof(SagaOrchestratorTriggerHandler<SecondBranchState, SharedBranchTrigger>),
            "litebus.saga.second-workflow");

        var reader = (IMessageReader) registry;

        var first = reader.Handlers.Single(handler =>
            handler.HandlerType == typeof(SagaOrchestratorTriggerHandler<FirstBranchState, SharedBranchTrigger>));
        var second = reader.Handlers.Single(handler =>
            handler.HandlerType == typeof(SagaOrchestratorTriggerHandler<SecondBranchState, SharedBranchTrigger>));

        first.SubscriberName.Should().Be("litebus.saga.first-workflow");
        second.SubscriberName.Should().Be("litebus.saga.second-workflow");
        first.SubscriberName.Should().NotBe(second.SubscriberName);
    }

    /// <summary>
    ///     Verifies an application handler without the attribute keeps no subscriber name.
    /// </summary>
    [Fact]
    public void ApplicationHandler_WithoutAttribute_ShouldHaveNoSubscriberName()
    {
        var provider = BuildComposition();

        var reader = provider.GetRequiredService<IMessageReader>();

        var probe = reader.Handlers.Single(handler =>
            handler.HandlerType == typeof(CloseBranchProbeHandler));

        probe.SubscriberName.Should().BeNull();
    }

    /// <summary>
    ///     Builds an isolated outbox composition with one composed step orchestrator.
    /// </summary>
    /// <returns>The composed service provider for one test.</returns>
    private static IServiceProvider BuildComposition()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 6, 6, 8, 0, 0, TimeSpan.Zero));

        var services = new ServiceCollection();
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(messaging => messaging.UseTimeProvider(clock));

            registry.AddEvents(builder =>
            {
                builder.Register<CloseBranch>();
                builder.Register<CloseBranchProbeHandler>();
            });

            registry.AddCommands(builder =>
            {
                builder.Register<CloseBranchCommand>();
                builder.Register<CloseBranchCommandHandler>();
            });

            registry.AddOutbox(outbox =>
            {
                outbox.Contracts.Register<CloseBranch>("tests.saga.close-branch");

                outbox.UseProcessorOptions(new OutboxProcessorOptions
                {
                    BatchSize = 10,
                    LeaseOwner = "saga-subscriber-name-tests",
                    DispatcherConcurrency = 1,
                    Retry = new RetryOptions { UseJitter = false }
                });

                outbox.UseInMemoryStorage(storage => storage.UseTimeProvider(clock));
                outbox.UseInProcessDispatch();
                outbox.EnableSaga(saga =>
                {
                    saga.AddOrchestrator<CloseBranchOrchestrator, BranchState, CloseBranch>();
                    saga.UseInMemoryStorage();
                });
            });
        });

        return services.BuildServiceProvider();
    }

    /// <summary>
    ///     The orchestrator state tracked for one branch-closing workflow in subscriber name tests.
    /// </summary>
    private sealed class BranchState
    {
        /// <summary>
        ///     Gets or sets the branch business key.
        /// </summary>
        public string? BranchId { get; set; }
    }

    /// <summary>
    ///     The orchestrator state for the first workflow in the shared-trigger naming test.
    /// </summary>
    private sealed class FirstBranchState
    {
    }

    /// <summary>
    ///     The orchestrator state for the second workflow in the shared-trigger naming test.
    /// </summary>
    private sealed class SecondBranchState
    {
    }

    /// <summary>
    ///     Trigger that starts the branch-closing workflow.
    /// </summary>
    /// <param name="BranchId">The branch business key.</param>
    private sealed record CloseBranch(string BranchId) : IEvent;

    /// <summary>
    ///     Trigger shared by two workflows in the shared-trigger naming test.
    /// </summary>
    /// <param name="BranchId">The branch business key.</param>
    private sealed record SharedBranchTrigger(string BranchId) : IEvent;

    /// <summary>
    ///     Participant command sent by workflow steps in subscriber name tests.
    /// </summary>
    /// <param name="Name">The step key that sent the command.</param>
    private sealed record CloseBranchCommand(string Name) : ICommand;

    /// <summary>
    ///     Records participant commands for the subscriber name tests.
    /// </summary>
    private sealed class CloseBranchCommandHandler : ICommandHandler<CloseBranchCommand>
    {
        /// <inheritdoc />
        public Task HandleAsync(CloseBranchCommand message, CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     Application event handler without a subscriber name for the negative test.
    /// </summary>
    private sealed class CloseBranchProbeHandler : IEventHandler<CloseBranch>
    {
        /// <inheritdoc />
        public Task HandleAsync(CloseBranch message, CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     Step orchestrator that closes one branch in subscriber name tests.
    /// </summary>
    private sealed class CloseBranchOrchestrator : ISagaOrchestrator<BranchState, CloseBranch>
    {
        /// <inheritdoc />
        public string SagaDefinitionId => "library.close-branch";

        /// <inheritdoc />
        public string CorrelationKey(CloseBranch trigger)
        {
            return trigger.BranchId;
        }

        /// <inheritdoc />
        public BranchState CreateInitialState(CloseBranch trigger)
        {
            return new BranchState { BranchId = trigger.BranchId };
        }

        /// <inheritdoc />
        public IReadOnlyList<SagaStep<BranchState>> Steps =>
        [
            new(
                "close",
                static (_, _, _) => Task.FromResult<StepOutcome>(new StepOutcome.Completed()),
                [])
        ];

        /// <inheritdoc />
        public Task CompleteAsync(BranchState state, ICommandMediator commands, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }
}
