using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Queries;
using LiteBus.Queries.Abstractions;
using LiteBus.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Mediator.UnitTests.DirectMediation;

/// <summary>
///     Verifies direct high-level mediation on <see cref="IMessageMediator" />, result projection on
///     <see cref="MediationResult{TMessageResult}" />, propagated refusal classification, and boundary delegation
///     outside command unit-of-work pipelines.
/// </summary>
[Collection("Sequential")]
public sealed class DirectMessageMediationTests : LiteBusTestBase
{
    [Fact]
    public async Task MediateAsync_VoidMessage_InvokesSingleHandler()
    {
        var log = new ConcurrentQueue<string>();
        var mediator = BuildProvider(log).GetRequiredService<IMessageMediator>();

        await mediator.MediateAsync(new PingMessage("hello")).ConfigureAwait(false);

        log.Should().Equal("ping:hello");
    }

    [Fact]
    public async Task MediateAsync_ResultMessagePassedAsObject_ExecutesTypedPipelineAndDiscardsResult()
    {
        var log = new ConcurrentQueue<string>();
        var mediator = BuildProvider(log).GetRequiredService<IMessageMediator>();
        object message = new DoubleNumberMessage(21);

        await mediator.MediateAsync(message).ConfigureAwait(false);

        log.Should().Equal("double:21");
    }

    [Fact]
    public async Task MediateAsync_ResultMessage_ReturnsTypedResult()
    {
        var log = new ConcurrentQueue<string>();
        var mediator = BuildProvider(log).GetRequiredService<IMessageMediator>();

        var answer = await mediator.MediateAsync(new DoubleNumberMessage(21)).ConfigureAwait(false);

        answer.Should().Be(42);
        log.Should().Equal("double:21");
    }

    [Fact]
    public async Task TryMediateAsync_SucceededAndRefusedMessages_ReturnStructuredOutcomes()
    {
        var log = new ConcurrentQueue<string>();
        var mediator = BuildProvider(log).GetRequiredService<IMessageMediator>();

        var ok = await mediator.TryMediateAsync(new DoubleNumberMessage(7)).ConfigureAwait(false);
        var denied = await mediator.TryMediateAsync(new GuardedDirectMessage(Allow: false)).ConfigureAwait(false);
        var invalid = await mediator.TryMediateAsync(new ValidatedDirectMessage("")).ConfigureAwait(false);
        var untypedDenied = await mediator.TryMediateAsync((object) new GuardedDirectMessage(Allow: false)).ConfigureAwait(false);

        ok.IsSuccess.Should().BeTrue();
        ok.HasValue.Should().BeTrue();
        ok.Value.Should().Be(14);

        denied.Outcome.Should().Be(MediationOutcome.Denied);
        denied.HasValue.Should().BeFalse();
        denied.Code.Should().Be("direct.denied");
        denied.Reason.Should().Be("denied by direct guard");

        invalid.Outcome.Should().Be(MediationOutcome.Invalid);
        invalid.HasValue.Should().BeFalse();
        invalid.Failures.Should().ContainSingle().Which.Member.Should().Be("Name");

        untypedDenied.Outcome.Should().Be(MediationOutcome.Denied);
        untypedDenied.Code.Should().Be("direct.denied");
    }

    [Fact]
    public async Task StreamAsync_StreamMessage_YieldsAllElementsAndSupportsTagRouting()
    {
        var log = new ConcurrentQueue<string>();
        var mediator = BuildProvider(log).GetRequiredService<IMessageMediator>();

        var items = new List<int>();
        await foreach (var item in mediator.StreamAsync(new CountStreamMessage(3), "primary").ConfigureAwait(false))
        {
            items.Add(item);
        }

        items.Should().Equal(1, 2, 3);
    }

    [Fact]
    public async Task EvaluateAsync_EvaluatesGuardsAndValidatorsWithoutRunningMainHandler()
    {
        var log = new ConcurrentQueue<string>();
        var mediator = BuildProvider(log).GetRequiredService<IMessageMediator>();

        var allowed = await mediator.EvaluateAsync(new GuardedDirectMessage(Allow: true)).ConfigureAwait(false);
        var denied = await mediator.EvaluateAsync(new GuardedDirectMessage(Allow: false)).ConfigureAwait(false);

        allowed.IsAllowed.Should().BeTrue();
        denied.IsDenied.Should().BeTrue();
        denied.Code.Should().Be("direct.denied");
        log.Should().BeEmpty();
    }

    [Fact]
    public async Task BoundaryMessageDelegatingToCommand_CommitsUnitOfWorkOnceAndPropagatesTenantIdentity()
    {
        var log = new ConcurrentQueue<string>();
        var uow = new CountingUnitOfWork();
        var mediator = BuildProvider(log, uow).GetRequiredService<IMessageMediator>();
        var settings = MessageMediationSettings.ForTenant("tenant-42");

        var result = await mediator
            .TryMediateAsync(new RecordUsageBoundaryMessage("tickets", 5), settings)
            .ConfigureAwait(false);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be("tenant-42:tickets:5");
        uow.CommitCount.Should().Be(1);
    }

    [Fact]
    public async Task BoundaryMessageDelegatingToRefusedCommand_RecordsDeniedOutcomeOnOuterCompletion()
    {
        var log = new ConcurrentQueue<string>();
        var uow = new CountingUnitOfWork();
        var completions = new ConcurrentQueue<(Type MessageType, MediationOutcome Outcome, string? Code)>();
        var mediator = BuildProvider(log, uow, completions).GetRequiredService<IMessageMediator>();

        var result = await mediator
            .TryMediateAsync(new RecordUsageBoundaryMessage("forbidden", 1))
            .ConfigureAwait(false);

        result.Outcome.Should().Be(MediationOutcome.Denied);
        result.Code.Should().Be("usage.metric-forbidden");
        uow.CommitCount.Should().Be(0);

        completions.Should().Contain(entry =>
            entry.MessageType == typeof(RecordUsageBoundaryMessage) &&
            entry.Outcome == MediationOutcome.Denied &&
            entry.Code == "usage.metric-forbidden");
    }

    [Fact]
    public async Task CommandCallingWriteBoundaryMessage_IsStillDeniedByForbidNestedCommands()
    {
        var log = new ConcurrentQueue<string>();
        var uow = new CountingUnitOfWork();
        var commands = BuildProvider(log, uow).GetRequiredService<ICommandMediator>();

        var act = async () => await commands.SendAsync(new OuterCommandCallingBoundaryWrite()).ConfigureAwait(false);

        var thrown = await act.Should().ThrowAsync<NestedMediationException>().ConfigureAwait(false);
        thrown.Which.InnerMessageType.Should().Be<RecordUsageInternalCommand>();
        thrown.Which.OuterMessageType.Should().Be<RecordUsageBoundaryMessage>();
        thrown.Which.Reason.Should().Contain(nameof(OuterCommandCallingBoundaryWrite));
        uow.CommitCount.Should().Be(0);
    }

    [Fact]
    public async Task CommandCallingReadOnlyBoundaryMessage_IsAllowedUnderForbidNestedCommands()
    {
        var log = new ConcurrentQueue<string>();
        var uow = new CountingUnitOfWork();
        var commands = BuildProvider(log, uow).GetRequiredService<ICommandMediator>();

        var answer = await commands.SendAsync(new OuterCommandCallingBoundaryRead()).ConfigureAwait(false);

        answer.Should().Be("entitled:pro");
        uow.CommitCount.Should().Be(1);
    }

    [Fact]
    public void MediationResult_Map_ProjectsSuccessAndPreservesRefusals()
    {
        var succeeded = MediationResult<int>.Succeeded(10).Map(static x => x.ToString(System.Globalization.CultureInfo.InvariantCulture));
        succeeded.Outcome.Should().Be(MediationOutcome.Succeeded);
        succeeded.HasValue.Should().BeTrue();
        succeeded.Value.Should().Be("10");

        var answered = MediationResult<int>.Answered(5, "cached", "cache.hit").Map(static x => x * 2);
        answered.Outcome.Should().Be(MediationOutcome.Answered);
        answered.HasValue.Should().BeTrue();
        answered.Value.Should().Be(10);
        answered.Reason.Should().Be("cached");
        answered.Code.Should().Be("cache.hit");

        var mapperCalled = false;
        var denied = MediationResult<int>.Denied("no access", "auth.denied", value: 99, hasValue: true)
            .Map(x =>
            {
                mapperCalled = true;
                return x.ToString(System.Globalization.CultureInfo.InvariantCulture);
            });
        mapperCalled.Should().BeFalse();
        denied.Outcome.Should().Be(MediationOutcome.Denied);
        denied.HasValue.Should().BeFalse();
        denied.Reason.Should().Be("no access");
        denied.Code.Should().Be("auth.denied");

        ValidationFailure[] failures = [new("required", "Name", "val.required")];
        var invalid = MediationResult<int>.Invalid("required", "val.required", failures)
            .Map(x =>
            {
                mapperCalled = true;
                return x;
            });
        mapperCalled.Should().BeFalse();
        invalid.Outcome.Should().Be(MediationOutcome.Invalid);
        invalid.Failures.Should().ContainSingle().Which.Code.Should().Be("val.required");

        var uninitialized = default(MediationResult<int>);
        var actUninitialized = () => uninitialized.Map(static x => x);
        actUninitialized.Should().Throw<InvalidOperationException>();

        var actNullMap = () => MediationResult<int>.Succeeded(1).Map<string>(null!);
        actNullMap.Should().Throw<ArgumentNullException>();
    }

    private static ServiceProvider BuildProvider(
        ConcurrentQueue<string> log,
        CountingUnitOfWork? unitOfWork = null,
        ConcurrentQueue<(Type MessageType, MediationOutcome Outcome, string? Code)>? completions = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(log);
        services.AddSingleton(unitOfWork ?? new CountingUnitOfWork());
        services.AddSingleton(completions ?? new ConcurrentQueue<(Type, MediationOutcome, string?)>());

        return services
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(messaging =>
                {
                    messaging.Register<PingMessage>();
                    messaging.Register<PingMessageHandler>();
                    messaging.Register<DoubleNumberMessage>();
                    messaging.Register<DoubleNumberMessageHandler>();
                    messaging.Register<GuardedDirectMessage>();
                    messaging.Register<GuardedDirectMessageGuard>();
                    messaging.Register<GuardedDirectMessageHandler>();
                    messaging.Register<ValidatedDirectMessage>();
                    messaging.Register<ValidatedDirectMessageValidator>();
                    messaging.Register<ValidatedDirectMessageHandler>();
                    messaging.Register<CountStreamMessage>();
                    messaging.Register<CountStreamMessageHandler>();
                    messaging.Register<RecordUsageBoundaryMessage>();
                    messaging.Register<RecordUsageBoundaryMessageHandler>();
                    messaging.Register<ReadEntitlementsBoundaryMessage>();
                    messaging.Register<ReadEntitlementsBoundaryMessageHandler>();
                    messaging.Register<BoundaryCompletionRecorder>();
                });

                registry.AddCommands(commands =>
                {
                    commands.Register<RecordUsageInternalCommand>();
                    commands.Register<RecordUsageInternalCommandGuard>();
                    commands.Register<RecordUsageInternalCommandHandler>();
                    commands.Register<OuterCommandCallingBoundaryWrite>();
                    commands.Register<OuterCommandCallingBoundaryWriteHandler>();
                    commands.Register<OuterCommandCallingBoundaryRead>();
                    commands.Register<OuterCommandCallingBoundaryReadHandler>();
                    commands.UseUnitOfWork<CountingUnitOfWorkProxy>();
                    commands.ForbidNestedCommands();
                });

                registry.AddQueries(queries =>
                {
                    queries.Register<ReadEntitlementsInternalQuery>();
                    queries.Register<ReadEntitlementsInternalQueryHandler>();
                });
            })
            .BuildServiceProvider();
    }
}

/// <summary>
///     Tracks how many times the unit of work committed.
/// </summary>
internal sealed class CountingUnitOfWork
{
    /// <summary>
    ///     Gets the number of commits recorded.
    /// </summary>
    public int CommitCount { get; private set; }

    /// <summary>
    ///     Records one commit.
    /// </summary>
    public void RecordCommit()
    {
        CommitCount++;
    }
}

/// <summary>
///     Scoped unit of work forwarding commits to the singleton <see cref="CountingUnitOfWork" />.
/// </summary>
internal sealed class CountingUnitOfWorkProxy : IUnitOfWork
{
    private readonly CountingUnitOfWork _counter;

    /// <summary>
    ///     Initializes a new instance of the <see cref="CountingUnitOfWorkProxy" /> class.
    /// </summary>
    /// <param name="counter">The commit counter.</param>
    public CountingUnitOfWorkProxy(CountingUnitOfWork counter)
    {
        _counter = counter;
    }

    /// <inheritdoc />
    public Task CommitAsync(CancellationToken cancellationToken = default)
    {
        _counter.RecordCommit();
        return Task.CompletedTask;
    }
}

internal sealed record PingMessage(string Payload);

internal sealed class PingMessageHandler : IAsyncMessageHandler<PingMessage>
{
    private readonly ConcurrentQueue<string> _log;

    public PingMessageHandler(ConcurrentQueue<string> log)
    {
        _log = log;
    }

    public Task HandleAsync(PingMessage message, CancellationToken cancellationToken = default)
    {
        _log.Enqueue("ping:" + message.Payload);
        return Task.CompletedTask;
    }
}

internal sealed record DoubleNumberMessage(int Value) : IProducesResult<int>;

internal sealed class DoubleNumberMessageHandler : IAsyncMessageHandler<DoubleNumberMessage, int>
{
    private readonly ConcurrentQueue<string> _log;

    public DoubleNumberMessageHandler(ConcurrentQueue<string> log)
    {
        _log = log;
    }

    public Task<int> HandleAsync(DoubleNumberMessage message, CancellationToken cancellationToken = default)
    {
        _log.Enqueue("double:" + message.Value);
        return Task.FromResult(message.Value * 2);
    }
}

internal sealed record GuardedDirectMessage(bool Allow) : IProducesResult<string>;

internal sealed class GuardedDirectMessageGuard : IMessageGuard<GuardedDirectMessage>
{
    public Task<Verdict> DecideAsync(GuardedDirectMessage message, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(message.Allow
            ? Verdict.Allow
            : Verdict.Deny("denied by direct guard", "direct.denied"));
    }
}

internal sealed class GuardedDirectMessageHandler : IAsyncMessageHandler<GuardedDirectMessage, string>
{
    private readonly ConcurrentQueue<string> _log;

    public GuardedDirectMessageHandler(ConcurrentQueue<string> log)
    {
        _log = log;
    }

    public Task<string> HandleAsync(GuardedDirectMessage message, CancellationToken cancellationToken = default)
    {
        _log.Enqueue("guarded:ran");
        return Task.FromResult("ok");
    }
}

internal sealed record ValidatedDirectMessage(string Name) : IProducesResult<string>;

internal sealed class ValidatedDirectMessageValidator : IMessageValidator<ValidatedDirectMessage>
{
    public Task<Validity> ValidateAsync(ValidatedDirectMessage message, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(string.IsNullOrWhiteSpace(message.Name)
            ? Validity.Invalid(new ValidationFailure("name is required", nameof(message.Name), "direct.name-required"))
            : Validity.Valid);
    }
}

internal sealed class ValidatedDirectMessageHandler : IAsyncMessageHandler<ValidatedDirectMessage, string>
{
    public Task<string> HandleAsync(ValidatedDirectMessage message, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(message.Name);
    }
}

internal sealed record CountStreamMessage(int Count) : IReadOnlyMessage, IStreamMessage<int>;

[HandlerTag("primary")]
internal sealed class CountStreamMessageHandler : IStreamMessageHandler<CountStreamMessage, int>
{
    public IAsyncEnumerable<int> StreamAsync(CountStreamMessage message, CancellationToken cancellationToken = default)
    {
        return YieldAsync(message.Count, cancellationToken);
    }

    private static async IAsyncEnumerable<int> YieldAsync(
        int count,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        for (var i = 1; i <= count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return i;
        }
    }
}

internal sealed record RecordUsageBoundaryMessage(string Metric, int Quantity) : IProducesResult<string>;

internal sealed class RecordUsageBoundaryMessageHandler : IAsyncMessageHandler<RecordUsageBoundaryMessage, string>
{
    private readonly ICommandMediator _commands;

    public RecordUsageBoundaryMessageHandler(ICommandMediator commands)
    {
        _commands = commands;
    }

    public Task<string> HandleAsync(RecordUsageBoundaryMessage message, CancellationToken cancellationToken = default)
    {
        return _commands.SendAsync(new RecordUsageInternalCommand(message.Metric, message.Quantity), cancellationToken);
    }
}

internal sealed record RecordUsageInternalCommand(string Metric, int Quantity) : ICommand<string>;

internal sealed class RecordUsageInternalCommandGuard : ICommandGuard<RecordUsageInternalCommand>
{
    public Task<Verdict> DecideAsync(RecordUsageInternalCommand message, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(string.Equals(message.Metric, "forbidden", StringComparison.Ordinal)
            ? Verdict.Deny("metric is forbidden", "usage.metric-forbidden")
            : Verdict.Allow);
    }
}

internal sealed class RecordUsageInternalCommandHandler : ICommandHandler<RecordUsageInternalCommand, string>
{
    private readonly IExecutionContext _executionContext;

    public RecordUsageInternalCommandHandler(IExecutionContext executionContext)
    {
        _executionContext = executionContext;
    }

    public Task<string> HandleAsync(RecordUsageInternalCommand message, CancellationToken cancellationToken = default)
    {
        return Task.FromResult($"{_executionContext.Identity.TenantId}:{message.Metric}:{message.Quantity}");
    }
}

internal sealed record ReadEntitlementsBoundaryMessage : IReadOnlyMessage, IProducesResult<string>;

internal sealed class ReadEntitlementsBoundaryMessageHandler : IAsyncMessageHandler<ReadEntitlementsBoundaryMessage, string>
{
    private readonly IQueryMediator _queries;

    public ReadEntitlementsBoundaryMessageHandler(IQueryMediator queries)
    {
        _queries = queries;
    }

    public Task<string> HandleAsync(ReadEntitlementsBoundaryMessage message, CancellationToken cancellationToken = default)
    {
        return _queries.QueryAsync(new ReadEntitlementsInternalQuery(), cancellationToken);
    }
}

internal sealed record ReadEntitlementsInternalQuery : IQuery<string>;

internal sealed class ReadEntitlementsInternalQueryHandler : IQueryHandler<ReadEntitlementsInternalQuery, string>
{
    public Task<string> HandleAsync(ReadEntitlementsInternalQuery message, CancellationToken cancellationToken = default)
    {
        return Task.FromResult("entitled:pro");
    }
}

internal sealed record OuterCommandCallingBoundaryWrite : ICommand;

internal sealed class OuterCommandCallingBoundaryWriteHandler : ICommandHandler<OuterCommandCallingBoundaryWrite>
{
    private readonly IMessageMediator _messages;

    public OuterCommandCallingBoundaryWriteHandler(IMessageMediator messages)
    {
        _messages = messages;
    }

    public Task HandleAsync(OuterCommandCallingBoundaryWrite message, CancellationToken cancellationToken = default)
    {
        return _messages.MediateAsync(new RecordUsageBoundaryMessage("tickets", 1), cancellationToken);
    }
}

internal sealed record OuterCommandCallingBoundaryRead : ICommand<string>;

internal sealed class OuterCommandCallingBoundaryReadHandler : ICommandHandler<OuterCommandCallingBoundaryRead, string>
{
    private readonly IMessageMediator _messages;

    public OuterCommandCallingBoundaryReadHandler(IMessageMediator messages)
    {
        _messages = messages;
    }

    public Task<string> HandleAsync(OuterCommandCallingBoundaryRead message, CancellationToken cancellationToken = default)
    {
        return _messages.MediateAsync(new ReadEntitlementsBoundaryMessage(), cancellationToken);
    }
}

internal sealed class BoundaryCompletionRecorder : IMessageCompletionHandler<RecordUsageBoundaryMessage, string>
{
    private readonly ConcurrentQueue<(Type MessageType, MediationOutcome Outcome, string? Code)> _completions;

    public BoundaryCompletionRecorder(ConcurrentQueue<(Type MessageType, MediationOutcome Outcome, string? Code)> completions)
    {
        _completions = completions;
    }

    public Task HandleCompletionAsync(MessageCompletionContext<RecordUsageBoundaryMessage, string> context, CancellationToken cancellationToken)
    {
        _completions.Enqueue((context.Message.GetType(), context.Outcome, context.Code));
        return Task.CompletedTask;
    }
}
