using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.UnitTests.Sqlite.Commands;

/// <summary>
///     Verifies that a command batch propagates the caller's identity and cause to every command mediation.
/// </summary>
public sealed class CommandBatchIdentityCauseTests
{
    /// <summary>
    ///     Verifies that a batch of commands without a result runs every mediation under the settings identity and cause.
    /// </summary>
    /// <returns>A task that completes when the assertions finish.</returns>
    [Fact]
    public async Task Batch_without_result_propagates_identity_and_cause()
    {
        var recorder = new BatchIdentityRecorder();
        var provider = BuildProvider(recorder);
        var identity = ExecutionIdentity.ForTenant("tenant-batch");
        var cause = new MediationCause("correlation-batch", "causation-batch", MediationCauseSource.Inbox);

        await provider.GetRequiredService<ICommandBatchMediator>()
            .SendManyAsync(
                [new BatchIdentityCommand()],
                new CommandBatchSettings
                {
                    Mediation = new CommandMediationSettings { Identity = identity, Cause = cause }
                })
            .ConfigureAwait(false);

        var observed = recorder.Observed.Should().ContainSingle().Which;
        observed.Identity.TenantId.Should().Be("tenant-batch");
        observed.Cause.Should().Be(cause);
    }

    /// <summary>
    ///     Verifies that a batch of result-bearing commands runs every mediation under the settings identity and cause.
    /// </summary>
    /// <returns>A task that completes when the assertions finish.</returns>
    [Fact]
    public async Task Batch_with_result_propagates_identity_and_cause()
    {
        var recorder = new BatchIdentityRecorder();
        var provider = BuildProvider(recorder);
        var identity = ExecutionIdentity.ForTenant("tenant-batch-result");
        var cause = new MediationCause("correlation-batch-result", "causation-batch-result", MediationCauseSource.Outbox);

        await provider.GetRequiredService<ICommandBatchMediator>()
            .SendManyAsync(
                [new BatchIdentityResultCommand()],
                new CommandBatchSettings
                {
                    Mediation = new CommandMediationSettings { Identity = identity, Cause = cause }
                })
            .ConfigureAwait(false);

        var observed = recorder.Observed.Should().ContainSingle().Which;
        observed.Identity.TenantId.Should().Be("tenant-batch-result");
        observed.Cause.Should().Be(cause);
    }

    /// <summary>
    ///     Builds a provider registering the batch identity test types.
    /// </summary>
    /// <param name="recorder">The recorder shared with the completion probe.</param>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildProvider(BatchIdentityRecorder recorder)
    {
        var services = new ServiceCollection();
        services.AddSingleton(recorder);

        return services
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });

                registry.AddCommands(builder =>
                {
                    builder.Register<BatchIdentityCommand>();
                    builder.Register<BatchIdentityCommandHandler>();
                    builder.Register<BatchIdentityResultCommand>();
                    builder.Register<BatchIdentityResultCommandHandler>();
                    builder.Register<BatchIdentityCompletionProbe>();
                });
            })
            .BuildServiceProvider();
    }

    /// <summary>
    ///     Records the identity and cause the completion probe observed for each mediation.
    /// </summary>
    private sealed class BatchIdentityRecorder
    {
        /// <summary>
        ///     Gets the observed identity and cause pairs, in mediation order.
        /// </summary>
        public List<(ExecutionIdentity Identity, MediationCause? Cause)> Observed { get; } = [];
    }

    /// <summary>
    ///     A batch command that declares no result.
    /// </summary>
    private sealed class BatchIdentityCommand : ICommand;

    /// <summary>
    ///     Handles <see cref="BatchIdentityCommand" /> without doing work the test would need to undo.
    /// </summary>
    private sealed class BatchIdentityCommandHandler : ICommandHandler<BatchIdentityCommand>
    {
        /// <inheritdoc />
        public Task HandleAsync(BatchIdentityCommand message, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(message);
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     A batch command that declares a result.
    /// </summary>
    private sealed class BatchIdentityResultCommand : ICommand<string>;

    /// <summary>
    ///     Handles <see cref="BatchIdentityResultCommand" /> by returning a fixed receipt value.
    /// </summary>
    private sealed class BatchIdentityResultCommandHandler : ICommandHandler<BatchIdentityResultCommand, string>
    {
        /// <inheritdoc />
        public Task<string> HandleAsync(BatchIdentityResultCommand message, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(message);
            return Task.FromResult("handled");
        }
    }

    /// <summary>
    ///     Records the identity from the completion context and the cause from the ambient execution context.
    /// </summary>
    private sealed class BatchIdentityCompletionProbe : ICommandCompletionHandler
    {
        /// <summary>
        ///     The recorder shared with the test.
        /// </summary>
        private readonly BatchIdentityRecorder _recorder;

        /// <summary>
        ///     Initializes a new instance of the <see cref="BatchIdentityCompletionProbe" /> class.
        /// </summary>
        /// <param name="recorder">The recorder shared with the test.</param>
        public BatchIdentityCompletionProbe(BatchIdentityRecorder recorder)
        {
            ArgumentNullException.ThrowIfNull(recorder);
            _recorder = recorder;
        }

        /// <inheritdoc />
        public Task HandleCompletionAsync(MessageCompletionContext<ICommand> context, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(context);

            var cause = AmbientExecutionContext.GetCurrentOrDefault()?.Cause;
            _recorder.Observed.Add((context.Identity, cause));
            return Task.CompletedTask;
        }
    }
}
