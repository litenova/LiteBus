using System.Collections.Generic;
using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Mediator.UnitTests.UseCases.Pipeline;

/// <summary>
///     Verifies that a fault in one completion handler does not skip the remaining completion handlers.
/// </summary>
[Collection("Sequential")]
public sealed class CompletionHandlerFaultContinuationTests : LiteBusTestBase
{
    /// <summary>
    ///     Builds a provider registering the fault continuation command and the given completion handlers.
    /// </summary>
    /// <param name="recorder">The recorder shared with the completion handlers.</param>
    /// <param name="completionHandlers">The completion handler types to register.</param>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildProvider(FaultContinuationRecorder recorder, params Type[] completionHandlers)
    {
        var services = new ServiceCollection();
        services.AddSingleton(recorder);

        return services
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });

                registry.AddCommands(builder =>
                {
                    builder.Register<FaultContinuationCommand>();
                    builder.Register<FaultContinuationCommandHandler>();
                    builder.Register<PresetFaultCommand>();
                    builder.Register<PresetFaultCommandHandler>();

                    foreach (var completionHandler in completionHandlers)
                    {
                        builder.Register(completionHandler);
                    }
                });
            })
            .BuildServiceProvider();
    }

    /// <summary>
    ///     Reads the suppressed completion faults attached to an exception, failing the test when none are attached.
    /// </summary>
    /// <param name="exception">The exception carrying the suppressed completion faults.</param>
    /// <returns>The suppressed completion faults, in the order the handlers ran.</returns>
    private static IReadOnlyList<Exception> SuppressedFaultsOf(Exception exception)
    {
        return exception.Data[MediationExceptionData.SuppressedCompletionFaults]
            .Should().BeAssignableTo<IReadOnlyList<Exception>>().Subject;
    }

    [Fact]
    public async Task Clean_mediation_still_runs_later_completion_handlers_after_a_fault()
    {
        var recorder = new FaultContinuationRecorder();
        var provider = BuildProvider(
            recorder,
            typeof(FaultContinuationEarlyThrowingCompletionHandler),
            typeof(FaultContinuationLateCompletionHandler));
        var mediator = provider.GetRequiredService<ICommandMediator>();

        var act = async () => await mediator.SendAsync(new FaultContinuationCommand()).ConfigureAwait(false);

        var thrown = await act.Should().ThrowAsync<NotSupportedException>().ConfigureAwait(false);

        thrown.Which.Message.Should().Be("early completion failed");
        recorder.Observed.ToArray().Should().Equal("early", "late");
    }

    [Fact]
    public async Task Clean_mediation_propagates_the_first_fault_with_later_faults_attached_to_it()
    {
        var recorder = new FaultContinuationRecorder();
        var provider = BuildProvider(
            recorder,
            typeof(FaultContinuationEarlyThrowingCompletionHandler),
            typeof(FaultContinuationMiddleThrowingCompletionHandler),
            typeof(FaultContinuationLateCompletionHandler));
        var mediator = provider.GetRequiredService<ICommandMediator>();

        var act = async () => await mediator.SendAsync(new FaultContinuationCommand()).ConfigureAwait(false);

        var thrown = await act.Should().ThrowAsync<NotSupportedException>().ConfigureAwait(false);

        thrown.Which.Message.Should().Be("early completion failed");
        recorder.Observed.ToArray().Should().Equal("early", "middle", "late");

        var suppressed = SuppressedFaultsOf(thrown.Which);
        suppressed.Should().ContainSingle();

        var fault = suppressed[0].Should().BeOfType<InvalidOperationException>().Subject;
        fault.Message.Should().Be("middle completion failed");
    }

    [Fact]
    public async Task Failed_mediation_attaches_every_completion_fault_to_the_original_exception()
    {
        var recorder = new FaultContinuationRecorder();
        var provider = BuildProvider(
            recorder,
            typeof(FaultContinuationEarlyThrowingCompletionHandler),
            typeof(FaultContinuationMiddleThrowingCompletionHandler),
            typeof(FaultContinuationLateCompletionHandler));
        var mediator = provider.GetRequiredService<ICommandMediator>();

        var act = async () => await mediator
            .SendAsync(new FaultContinuationCommand { ShouldThrow = true }).ConfigureAwait(false);

        var thrown = await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

        thrown.Which.Message.Should().Be("handler failed");
        recorder.Observed.ToArray().Should().Equal("early", "middle", "late");

        var suppressed = SuppressedFaultsOf(thrown.Which);
        suppressed.Should().HaveCount(2);
        suppressed[0].Should().BeOfType<NotSupportedException>().Subject.Message.Should().Be("early completion failed");
        suppressed[1].Should().BeOfType<InvalidOperationException>().Subject.Message.Should().Be("middle completion failed");
    }

    [Fact]
    public async Task Clean_mediation_propagates_a_message_fault_ahead_of_an_earlier_completion_fault()
    {
        var recorder = new FaultContinuationRecorder();
        var provider = BuildProvider(
            recorder,
            typeof(FaultContinuationEarlyThrowingCompletionHandler),
            typeof(MessageFaultCompletionHandler),
            typeof(FaultContinuationLateCompletionHandler));
        var mediator = provider.GetRequiredService<ICommandMediator>();

        var act = async () => await mediator.SendAsync(new FaultContinuationCommand()).ConfigureAwait(false);

        var thrown = await act.Should().ThrowAsync<MessageFaultException>().ConfigureAwait(false);

        thrown.Which.Code.Should().Be("completion.configuration-fault");
        thrown.Which.Reason.Should().Be("the completion configuration fault");
        recorder.Observed.ToArray().Should().Equal("early", "fault", "late");

        var suppressed = SuppressedFaultsOf(thrown.Which);
        suppressed.Should().ContainSingle();
        suppressed[0].Should().BeOfType<NotSupportedException>().Subject.Message.Should().Be("early completion failed");
    }

    [Fact]
    public async Task Clean_mediation_appends_later_faults_to_faults_already_attached_to_the_propagating_fault()
    {
        var recorder = new FaultContinuationRecorder();
        var provider = BuildProvider(
            recorder,
            typeof(PresetSuppressedFaultCompletionHandler),
            typeof(FaultContinuationMiddleThrowingCompletionHandler),
            typeof(FaultContinuationLateCompletionHandler));
        var mediator = provider.GetRequiredService<ICommandMediator>();

        var act = async () => await mediator.SendAsync(new FaultContinuationCommand()).ConfigureAwait(false);

        var thrown = await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

        thrown.Which.Message.Should().Be("preset completion failed");
        recorder.Observed.ToArray().Should().Equal("preset", "middle", "late");

        var suppressed = SuppressedFaultsOf(thrown.Which);
        suppressed.Should().HaveCount(2);
        suppressed[0].Should().BeOfType<ArgumentException>().Subject.Message.Should().Be("nested completion failed");
        suppressed[1].Should().BeOfType<InvalidOperationException>().Subject.Message.Should().Be("middle completion failed");
    }

    [Fact]
    public async Task Failed_mediation_appends_completion_faults_to_faults_already_attached_to_the_handler_fault()
    {
        var recorder = new FaultContinuationRecorder();
        var provider = BuildProvider(
            recorder,
            typeof(PresetEarlyThrowingCompletionHandler),
            typeof(PresetMiddleThrowingCompletionHandler));
        var mediator = provider.GetRequiredService<ICommandMediator>();

        var act = async () => await mediator.SendAsync(new PresetFaultCommand()).ConfigureAwait(false);

        var thrown = await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

        thrown.Which.Message.Should().Be("handler failed");
        recorder.Observed.ToArray().Should().Equal("early", "middle");

        var suppressed = SuppressedFaultsOf(thrown.Which);
        suppressed.Should().HaveCount(3);
        suppressed[0].Should().BeOfType<ArgumentException>().Subject.Message.Should().Be("nested completion failed");
        suppressed[1].Should().BeOfType<NotSupportedException>().Subject.Message.Should().Be("early completion failed");
        suppressed[2].Should().BeOfType<InvalidOperationException>().Subject.Message.Should().Be("middle completion failed");
    }

    [HandlerPriority(HandlerPriorities.UnitOfWork)]
    private sealed class MessageFaultCompletionHandler : ICommandCompletionHandler<FaultContinuationCommand>
    {
        private readonly FaultContinuationRecorder _recorder;

        public MessageFaultCompletionHandler(FaultContinuationRecorder recorder)
        {
            _recorder = recorder;
        }

        /// <inheritdoc />
        public Task HandleCompletionAsync(MessageCompletionContext<FaultContinuationCommand> context, CancellationToken cancellationToken)
        {
            _recorder.Observed.Enqueue("fault");
            throw new MessageFaultException(
                typeof(FaultContinuationCommand),
                "completion.configuration-fault",
                "the completion configuration fault");
        }
    }

    private sealed class PresetSuppressedFaultCompletionHandler : ICommandCompletionHandler<FaultContinuationCommand>
    {
        private readonly FaultContinuationRecorder _recorder;

        public PresetSuppressedFaultCompletionHandler(FaultContinuationRecorder recorder)
        {
            _recorder = recorder;
        }

        /// <inheritdoc />
        public Task HandleCompletionAsync(MessageCompletionContext<FaultContinuationCommand> context, CancellationToken cancellationToken)
        {
            _recorder.Observed.Enqueue("preset");

            var failure = new InvalidOperationException("preset completion failed");
            failure.Data[MediationExceptionData.SuppressedCompletionFaults] =
                new List<Exception> { new ArgumentException("nested completion failed") };
            throw failure;
        }
    }

    private sealed class PresetFaultCommand : ICommand;

    private sealed class PresetFaultCommandHandler : ICommandHandler<PresetFaultCommand>
    {
        /// <inheritdoc />
        public Task HandleAsync(PresetFaultCommand message, CancellationToken cancellationToken = default)
        {
            var failure = new InvalidOperationException("handler failed");
            failure.Data[MediationExceptionData.SuppressedCompletionFaults] =
                new List<Exception> { new ArgumentException("nested completion failed") };
            throw failure;
        }
    }

    private sealed class PresetEarlyThrowingCompletionHandler : ICommandCompletionHandler<PresetFaultCommand>
    {
        private readonly FaultContinuationRecorder _recorder;

        public PresetEarlyThrowingCompletionHandler(FaultContinuationRecorder recorder)
        {
            _recorder = recorder;
        }

        /// <inheritdoc />
        public Task HandleCompletionAsync(MessageCompletionContext<PresetFaultCommand> context, CancellationToken cancellationToken)
        {
            _recorder.Observed.Enqueue("early");
            throw new NotSupportedException("early completion failed");
        }
    }

    [HandlerPriority(HandlerPriorities.UnitOfWork)]
    private sealed class PresetMiddleThrowingCompletionHandler : ICommandCompletionHandler<PresetFaultCommand>
    {
        private readonly FaultContinuationRecorder _recorder;

        public PresetMiddleThrowingCompletionHandler(FaultContinuationRecorder recorder)
        {
            _recorder = recorder;
        }

        /// <inheritdoc />
        public Task HandleCompletionAsync(MessageCompletionContext<PresetFaultCommand> context, CancellationToken cancellationToken)
        {
            _recorder.Observed.Enqueue("middle");
            throw new InvalidOperationException("middle completion failed");
        }
    }
}
