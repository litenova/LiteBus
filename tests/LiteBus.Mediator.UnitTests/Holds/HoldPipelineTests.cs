using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Holds;
using LiteBus.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Mediator.UnitTests.Holds;

/// <summary>
///     Verifies that declared pipeline holds serialize exclusive mediations, overlap shared ones, order multi-key
///     acquisition canonically, refuse with the declaration's code on timeout, and release after every outcome.
/// </summary>
[Collection("Sequential")]
public sealed class HoldPipelineTests : LiteBusTestBase
{
    /// <summary>
    ///     Builds a provider registering holds and the given types.
    /// </summary>
    /// <param name="configure">Registers additional test services before LiteBus builds.</param>
    /// <param name="types">The command, handler, and definition types to register.</param>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildProvider(Action<ServiceCollection> configure, params Type[] types)
    {
        var services = new ServiceCollection();
        configure(services);

        return services
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(messaging => messaging.UseHolds());

                registry.AddCommands(builder =>
                {
                    foreach (var type in types)
                    {
                        builder.Register(type);
                    }
                });
            })
            .BuildServiceProvider();
    }

    /// <summary>
    ///     Verifies that the pipeline priorities place acquisition before the handler and release after the unit of work.
    /// </summary>
    [Fact]
    public void The_hold_priorities_fix_acquisition_before_the_handler_and_release_after_the_unit_of_work()
    {
        HandlerPriorities.HoldAcquire.Should().Be(HandlerPriorities.ReservedFloor + 300);
        HandlerPriorities.HoldRelease.Should().Be(HandlerPriorities.UnitOfWork + 100);
    }

    /// <summary>
    ///     Verifies that the default conflict code carries the stable value the refusal catalog maps.
    /// </summary>
    [Fact]
    public void The_default_conflict_code_carries_the_stable_value()
    {
        HoldDeclaration.DefaultConflictRefusalCode.Should().Be("litebus.hold.conflict");
    }

    /// <summary>
    ///     Verifies that an exclusive hold denies a competing mediation with the default code while the first handler runs.
    /// </summary>
    [Fact]
    public async Task An_exclusive_hold_denies_a_competing_mediation_while_the_first_handler_runs()
    {
        var coordinator = new HoldGateCoordinator();
        var provider = BuildProvider(
            services => { services.AddSingleton(coordinator); },
            typeof(BlockingExclusiveCommand),
            typeof(BlockingExclusiveCommandHandler),
            typeof(BlockingExclusiveCommandHoldDefinition));
        var mediator = provider.GetRequiredService<ICommandMediator>();

        var first = new BlockingExclusiveCommand();
        var firstTask = Task.Run(() => mediator.SendAsync(first));

        try
        {
            await coordinator.FirstInside.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

            var second = new BlockingExclusiveCommand();
            var act = async () => await mediator.SendAsync(second).ConfigureAwait(false);

            var thrown = await act.Should().ThrowAsync<LiteBusMessageDeniedException>().ConfigureAwait(false);
            thrown.Which.Code.Should().Be(HoldDeclaration.DefaultConflictRefusalCode);
            thrown.Which.Reason.Should().Contain("ledger-1");
            second.HandlerRan.Should().BeFalse();
        }
        finally
        {
            coordinator.Release.TrySetResult(true);
        }

        await firstTask.ConfigureAwait(false);
        first.HandlerRan.Should().BeTrue();
    }

    /// <summary>
    ///     Verifies that a competing mediation proceeds once the first mediation released its hold.
    /// </summary>
    [Fact]
    public async Task A_mediation_after_release_acquires_the_same_hold()
    {
        var provider = BuildProvider(
            _ => { },
            typeof(ExclusiveHoldCommand),
            typeof(ExclusiveHoldCommandHandler),
            typeof(ExclusiveHoldCommandHoldDefinition));
        var mediator = provider.GetRequiredService<ICommandMediator>();

        var first = new ExclusiveHoldCommand();
        await mediator.SendAsync(first).ConfigureAwait(false);

        var second = new ExclusiveHoldCommand();
        await mediator.SendAsync(second).ConfigureAwait(false);

        first.HandlerRan.Should().BeTrue();
        second.HandlerRan.Should().BeTrue();
    }

    /// <summary>
    ///     Verifies that two shared holders run inside the gate at the same time.
    /// </summary>
    [Fact]
    public async Task Shared_holds_overlap_while_both_handlers_run()
    {
        var coordinator = new HoldGateCoordinator();
        var provider = BuildProvider(
            services => { services.AddSingleton(coordinator); },
            typeof(SharedBlockingCommand),
            typeof(SharedBlockingCommandHandler),
            typeof(SharedBlockingCommandHoldDefinition));
        var mediator = provider.GetRequiredService<ICommandMediator>();

        var first = new SharedBlockingCommand();
        var firstTask = Task.Run(() => mediator.SendAsync(first));

        try
        {
            await coordinator.FirstInside.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

            var second = new SharedBlockingCommand();
            var secondTask = Task.Run(() => mediator.SendAsync(second));

            try
            {
                await coordinator.BothInside.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            }
            finally
            {
                coordinator.Release.TrySetResult(true);
            }

            await secondTask.ConfigureAwait(false);
            second.HandlerRan.Should().BeTrue();
        }
        finally
        {
            coordinator.Release.TrySetResult(true);
        }

        await firstTask.ConfigureAwait(false);
        first.HandlerRan.Should().BeTrue();
    }

    /// <summary>
    ///     Verifies that a timeout carries the declaration's custom refusal code instead of the default.
    /// </summary>
    [Fact]
    public async Task A_timeout_carries_the_declaration_custom_conflict_code()
    {
        var provider = BuildProvider(
            _ => { },
            typeof(CustomCodeHoldCommand),
            typeof(CustomCodeHoldCommandHandler),
            typeof(CustomCodeHoldCommandHoldDefinition));
        var holds = provider.GetRequiredService<IHoldProvider>();

        var existing = await holds
            .AcquireAsync(
                new HoldAcquireRequest(
                    [new HoldKey("ledger-custom", HoldMode.Exclusive)],
                    TimeSpan.FromSeconds(5),
                    HoldDeclaration.DefaultConflictRefusalCode),
                CancellationToken.None)
            .ConfigureAwait(false);

        try
        {
            var command = new CustomCodeHoldCommand();
            var act = async () => await provider.GetRequiredService<ICommandMediator>().SendAsync(command).ConfigureAwait(false);

            var thrown = await act.Should().ThrowAsync<LiteBusMessageDeniedException>().ConfigureAwait(false);
            thrown.Which.Code.Should().Be(CustomCodeHoldCommandHoldDefinition.ConflictCode);
            command.HandlerRan.Should().BeFalse();
        }
        finally
        {
            await existing.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that multi-key acquisition reaches the provider sorted ordinally with exclusive first on ties.
    /// </summary>
    [Fact]
    public async Task Multi_key_acquisition_reaches_the_provider_in_canonical_order()
    {
        var spy = new CapturingHoldProvider();
        var provider = BuildProvider(
            services => { services.AddSingleton<IHoldProvider>(spy); },
            typeof(MultiHoldCommand),
            typeof(MultiHoldCommandHandler),
            typeof(MultiHoldCommandHoldDefinition));

        var command = new MultiHoldCommand();
        await provider.GetRequiredService<ICommandMediator>().SendAsync(command).ConfigureAwait(false);

        command.HandlerRan.Should().BeTrue();
        spy.AcquireCount.Should().Be(1);
        spy.LastOrderedKeys.Should().HaveCount(3);
        spy.LastOrderedKeys![0].Key.Should().Be("alpha");
        spy.LastOrderedKeys[0].Mode.Should().Be(HoldMode.Exclusive);
        spy.LastOrderedKeys[1].Key.Should().Be("middle");
        spy.LastOrderedKeys[1].Mode.Should().Be(HoldMode.Shared);
        spy.LastOrderedKeys[2].Key.Should().Be("zeta");
        spy.LastOrderedKeys[2].Mode.Should().Be(HoldMode.Shared);
    }

    /// <summary>
    ///     Verifies that a hold releases after a failure, so the next mediation of the same key proceeds.
    /// </summary>
    [Fact]
    public async Task A_hold_releases_after_the_handler_fails()
    {
        var provider = BuildProvider(
            _ => { },
            typeof(FailingHoldCommand),
            typeof(FailingHoldCommandHandler),
            typeof(FailingHoldCommandHoldDefinition));
        var mediator = provider.GetRequiredService<ICommandMediator>();

        var failing = new FailingHoldCommand { ShouldThrow = true };
        var act = async () => await mediator.SendAsync(failing).ConfigureAwait(false);
        await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

        var retry = new FailingHoldCommand();
        await mediator.SendAsync(retry).ConfigureAwait(false);

        retry.HandlerRan.Should().BeTrue();
    }

    /// <summary>
    ///     Verifies that a message declaring no holds mediates unchanged and never touches the provider.
    /// </summary>
    [Fact]
    public async Task A_message_declaring_no_holds_never_touches_the_provider()
    {
        var spy = new CapturingHoldProvider();
        var provider = BuildProvider(
            services => { services.AddSingleton<IHoldProvider>(spy); },
            typeof(PlainCommand),
            typeof(PlainCommandHandler));

        var command = new PlainCommand();
        await provider.GetRequiredService<ICommandMediator>().SendAsync(command).ConfigureAwait(false);

        command.HandlerRan.Should().BeTrue();
        spy.AcquireCount.Should().Be(0);
    }

    /// <summary>
    ///     Verifies that repeating the holds registration keeps one working composition.
    /// </summary>
    [Fact]
    public async Task Repeating_the_holds_registration_keeps_one_working_composition()
    {
        using var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(messaging =>
                {
                    messaging.UseHolds();
                    messaging.UseHolds();
                });

                registry.AddCommands(builder =>
                {
                    builder.Register<PlainCommand>();
                    builder.Register<PlainCommandHandler>();
                });
            })
            .BuildServiceProvider();

        var command = new PlainCommand();
        await provider.GetRequiredService<ICommandMediator>().SendAsync(command).ConfigureAwait(false);

        command.HandlerRan.Should().BeTrue();
    }
}
