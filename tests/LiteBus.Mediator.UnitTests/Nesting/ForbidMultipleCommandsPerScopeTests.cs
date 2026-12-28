using System.Collections.Concurrent;
using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Commands.Nesting;
using LiteBus.Events;
using LiteBus.Events.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Queries;
using LiteBus.Queries.Abstractions;
using LiteBus.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Mediator.UnitTests.Nesting;

/// <summary>
///     Verifies <see cref="CommandModuleBuilderNestingExtensions.ForbidMultipleCommandsPerScope(CommandModuleBuilder)" />
///     allows a single command or a single command batch inside a non-command enclosing mediation, denies a second
///     independent commit boundary, and leaves multi-subscriber root event broadcasts unaffected.
/// </summary>
[Collection("Sequential")]
public sealed class ForbidMultipleCommandsPerScopeTests : LiteBusTestBase
{
    [Fact]
    public async Task Single_command_with_surrounding_queries_inside_boundary_message_is_allowed()
    {
        var executed = new ConcurrentQueue<string>();
        var mediator = BuildProvider(executed, forbidMultiple: true).GetRequiredService<IMessageMediator>();

        await mediator.MediateAsync(new ScopeBoundaryMessage(ScopeBoundaryMode.QueryThenOneCommandThenQuery)).ConfigureAwait(false);

        executed.Should().Equal("query", "cmd:first", "query");
    }

    [Fact]
    public async Task Two_sequential_commands_inside_boundary_message_deny_the_second()
    {
        var executed = new ConcurrentQueue<string>();
        var mediator = BuildProvider(executed, forbidMultiple: true).GetRequiredService<IMessageMediator>();

        var act = async () => await mediator
            .MediateAsync(new ScopeBoundaryMessage(ScopeBoundaryMode.TwoCommands))
            .ConfigureAwait(false);

        var thrown = await act.Should().ThrowAsync<NestedMediationException>().ConfigureAwait(false);
        thrown.Which.Code.Should().Be(ForbidMultipleCommandsPerScopeRule.MultipleCommandsInScope);
        thrown.Which.InnerMessageType.Should().Be<SecondScopedCommand>();
        thrown.Which.Reason.Should().Contain(nameof(FirstScopedCommand)).And.Contain(nameof(ScopeBoundaryMessage));

        executed.Should().Equal("cmd:first");
    }

    [Fact]
    public async Task Single_command_batch_with_multiple_commands_inside_boundary_message_is_allowed()
    {
        var executed = new ConcurrentQueue<string>();
        var mediator = BuildProvider(executed, forbidMultiple: true).GetRequiredService<IMessageMediator>();

        await mediator.MediateAsync(new ScopeBoundaryMessage(ScopeBoundaryMode.SingleBatch)).ConfigureAwait(false);

        executed.Should().Equal("cmd:first", "cmd:second");
    }

    [Fact]
    public async Task Command_after_command_batch_inside_boundary_message_is_denied()
    {
        var executed = new ConcurrentQueue<string>();
        var mediator = BuildProvider(executed, forbidMultiple: true).GetRequiredService<IMessageMediator>();

        var act = async () => await mediator
            .MediateAsync(new ScopeBoundaryMessage(ScopeBoundaryMode.BatchThenCommand))
            .ConfigureAwait(false);

        var thrown = await act.Should().ThrowAsync<NestedMediationException>().ConfigureAwait(false);
        thrown.Which.Code.Should().Be(ForbidMultipleCommandsPerScopeRule.MultipleCommandsInScope);
        thrown.Which.InnerMessageType.Should().Be<SecondScopedCommand>();

        executed.Should().Equal("cmd:first");
    }

    [Fact]
    public async Task Nested_boundary_messages_dispatching_two_commands_deny_the_second()
    {
        var executed = new ConcurrentQueue<string>();
        var mediator = BuildProvider(executed, forbidMultiple: true).GetRequiredService<IMessageMediator>();

        var act = async () => await mediator
            .MediateAsync(new ScopeBoundaryMessage(ScopeBoundaryMode.NestedBoundariesTwoCommands))
            .ConfigureAwait(false);

        var thrown = await act.Should().ThrowAsync<NestedMediationException>().ConfigureAwait(false);
        thrown.Which.Code.Should().Be(ForbidMultipleCommandsPerScopeRule.MultipleCommandsInScope);
        executed.Should().Equal("cmd:first");
    }

    [Fact]
    public async Task Multiple_root_event_subscribers_each_sending_a_command_are_allowed()
    {
        var executed = new ConcurrentQueue<string>();
        var events = BuildProvider(executed, forbidMultiple: true).GetRequiredService<IEventMediator>();

        await events.PublishAsync(new MultiSubscriberScopeEvent()).ConfigureAwait(false);

        executed.Should().BeEquivalentTo(["cmd:first", "cmd:second"]);
    }

    [Fact]
    public async Task Without_the_setting_two_commands_inside_boundary_message_are_allowed()
    {
        var executed = new ConcurrentQueue<string>();
        var mediator = BuildProvider(executed, forbidMultiple: false).GetRequiredService<IMessageMediator>();

        await mediator.MediateAsync(new ScopeBoundaryMessage(ScopeBoundaryMode.TwoCommands)).ConfigureAwait(false);

        executed.Should().Equal("cmd:first", "cmd:second");
    }

    private static ServiceProvider BuildProvider(ConcurrentQueue<string> executed, bool forbidMultiple)
    {
        var services = new ServiceCollection();
        services.AddSingleton(executed);

        return services
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(messaging =>
                {
                    messaging.Register<ScopeBoundaryMessage>();
                    messaging.Register<ScopeBoundaryMessageHandler>();
                    messaging.Register<InnerFirstBoundaryMessage>();
                    messaging.Register<InnerFirstBoundaryMessageHandler>();
                    messaging.Register<InnerSecondBoundaryMessage>();
                    messaging.Register<InnerSecondBoundaryMessageHandler>();
                });

                registry.AddCommands(commands =>
                {
                    commands.Register<FirstScopedCommand>();
                    commands.Register<FirstScopedCommandHandler>();
                    commands.Register<SecondScopedCommand>();
                    commands.Register<SecondScopedCommandHandler>();
                    commands.ForbidNestedCommands();

                    if (forbidMultiple)
                    {
                        commands.ForbidMultipleCommandsPerScope();
                    }
                });

                registry.AddQueries(queries =>
                {
                    queries.Register<ScopedProbeQuery>();
                    queries.Register<ScopedProbeQueryHandler>();
                });

                registry.AddEvents(events =>
                {
                    events.Register<MultiSubscriberScopeEvent>();
                    events.Register<FirstSubscriberEventHandler>();
                    events.Register<SecondSubscriberEventHandler>();
                });
            })
            .BuildServiceProvider();
    }
}

internal enum ScopeBoundaryMode
{
    QueryThenOneCommandThenQuery,
    TwoCommands,
    SingleBatch,
    BatchThenCommand,
    NestedBoundariesTwoCommands
}

internal sealed record ScopeBoundaryMessage(ScopeBoundaryMode Mode);

internal sealed class ScopeBoundaryMessageHandler : IAsyncMessageHandler<ScopeBoundaryMessage>
{
    private readonly ICommandBatchMediator _batches;
    private readonly ICommandMediator _commands;
    private readonly IMessageMediator _messages;
    private readonly IQueryMediator _queries;

    public ScopeBoundaryMessageHandler(
        ICommandMediator commands,
        ICommandBatchMediator batches,
        IQueryMediator queries,
        IMessageMediator messages)
    {
        _commands = commands;
        _batches = batches;
        _queries = queries;
        _messages = messages;
    }

    public async Task HandleAsync(ScopeBoundaryMessage message, CancellationToken cancellationToken = default)
    {
        switch (message.Mode)
        {
            case ScopeBoundaryMode.QueryThenOneCommandThenQuery:
                await _queries.QueryAsync(new ScopedProbeQuery(), cancellationToken).ConfigureAwait(false);
                await _commands.SendAsync(new FirstScopedCommand(), cancellationToken).ConfigureAwait(false);
                await _queries.QueryAsync(new ScopedProbeQuery(), cancellationToken).ConfigureAwait(false);
                break;

            case ScopeBoundaryMode.TwoCommands:
                await _commands.SendAsync(new FirstScopedCommand(), cancellationToken).ConfigureAwait(false);
                await _commands.SendAsync(new SecondScopedCommand(), cancellationToken).ConfigureAwait(false);
                break;

            case ScopeBoundaryMode.SingleBatch:
                await _batches
                    .SendManyAsync([new FirstScopedCommand(), new SecondScopedCommand()], cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                break;

            case ScopeBoundaryMode.BatchThenCommand:
                await _batches
                    .SendManyAsync([new FirstScopedCommand()], cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                await _commands.SendAsync(new SecondScopedCommand(), cancellationToken).ConfigureAwait(false);
                break;

            case ScopeBoundaryMode.NestedBoundariesTwoCommands:
                await _messages.MediateAsync(new InnerFirstBoundaryMessage(), cancellationToken).ConfigureAwait(false);
                await _messages.MediateAsync(new InnerSecondBoundaryMessage(), cancellationToken).ConfigureAwait(false);
                break;
        }
    }
}

internal sealed record InnerFirstBoundaryMessage;

internal sealed class InnerFirstBoundaryMessageHandler : IAsyncMessageHandler<InnerFirstBoundaryMessage>
{
    private readonly ICommandMediator _commands;

    public InnerFirstBoundaryMessageHandler(ICommandMediator commands)
    {
        _commands = commands;
    }

    public Task HandleAsync(InnerFirstBoundaryMessage message, CancellationToken cancellationToken = default)
    {
        return _commands.SendAsync(new FirstScopedCommand(), cancellationToken);
    }
}

internal sealed record InnerSecondBoundaryMessage;

internal sealed class InnerSecondBoundaryMessageHandler : IAsyncMessageHandler<InnerSecondBoundaryMessage>
{
    private readonly ICommandMediator _commands;

    public InnerSecondBoundaryMessageHandler(ICommandMediator commands)
    {
        _commands = commands;
    }

    public Task HandleAsync(InnerSecondBoundaryMessage message, CancellationToken cancellationToken = default)
    {
        return _commands.SendAsync(new SecondScopedCommand(), cancellationToken);
    }
}

internal sealed record FirstScopedCommand : ICommand;

internal sealed class FirstScopedCommandHandler : ICommandHandler<FirstScopedCommand>
{
    private readonly ConcurrentQueue<string> _executed;

    public FirstScopedCommandHandler(ConcurrentQueue<string> executed)
    {
        _executed = executed;
    }

    public Task HandleAsync(FirstScopedCommand message, CancellationToken cancellationToken = default)
    {
        _executed.Enqueue("cmd:first");
        return Task.CompletedTask;
    }
}

internal sealed record SecondScopedCommand : ICommand;

internal sealed class SecondScopedCommandHandler : ICommandHandler<SecondScopedCommand>
{
    private readonly ConcurrentQueue<string> _executed;

    public SecondScopedCommandHandler(ConcurrentQueue<string> executed)
    {
        _executed = executed;
    }

    public Task HandleAsync(SecondScopedCommand message, CancellationToken cancellationToken = default)
    {
        _executed.Enqueue("cmd:second");
        return Task.CompletedTask;
    }
}

internal sealed record ScopedProbeQuery : IQuery<string>;

internal sealed class ScopedProbeQueryHandler : IQueryHandler<ScopedProbeQuery, string>
{
    private readonly ConcurrentQueue<string> _executed;

    public ScopedProbeQueryHandler(ConcurrentQueue<string> executed)
    {
        _executed = executed;
    }

    public Task<string> HandleAsync(ScopedProbeQuery message, CancellationToken cancellationToken = default)
    {
        _executed.Enqueue("query");
        return Task.FromResult("ok");
    }
}

internal sealed record MultiSubscriberScopeEvent : IEvent;

internal sealed class FirstSubscriberEventHandler : IEventHandler<MultiSubscriberScopeEvent>
{
    private readonly ICommandMediator _commands;

    public FirstSubscriberEventHandler(ICommandMediator commands)
    {
        _commands = commands;
    }

    public Task HandleAsync(MultiSubscriberScopeEvent message, CancellationToken cancellationToken = default)
    {
        return _commands.SendAsync(new FirstScopedCommand(), cancellationToken);
    }
}

internal sealed class SecondSubscriberEventHandler : IEventHandler<MultiSubscriberScopeEvent>
{
    private readonly ICommandMediator _commands;

    public SecondSubscriberEventHandler(ICommandMediator commands)
    {
        _commands = commands;
    }

    public Task HandleAsync(MultiSubscriberScopeEvent message, CancellationToken cancellationToken = default)
    {
        return _commands.SendAsync(new SecondScopedCommand(), cancellationToken);
    }
}
