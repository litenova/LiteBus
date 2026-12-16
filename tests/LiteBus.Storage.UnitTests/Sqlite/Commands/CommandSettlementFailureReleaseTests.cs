using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.UnitTests.Sqlite.Commands;

/// <summary>
///     Verifies that a failed commit rolls back the begun unit of work, and that a failed idempotency settlement
///     releases the granted claim instead of leaking it until the claim timeout.
/// </summary>
public sealed class CommandSettlementFailureReleaseTests
{
    /// <summary>
    ///     Verifies that rolling back runs when the single-mediation commit throws after <c>BeginAsync</c>.
    /// </summary>
    /// <returns>A task that completes when the assertions finish.</returns>
    [Fact]
    public async Task Commit_failure_rolls_back_the_begun_unit_of_work()
    {
        var recorder = new CommitRecorder();
        var provider = BuildCommitProvider(recorder);

        var act = async () => await provider.GetRequiredService<ICommandMediator>()
            .SendAsync(new CommitProbeCommand()).ConfigureAwait(false);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("commit failed").ConfigureAwait(false);
        recorder.Events.Should().Equal("begin", "rollback");
    }

    /// <summary>
    ///     Verifies that a claim whose result cannot be serialized is released with its granted token.
    /// </summary>
    /// <returns>A task that completes when the assertions finish.</returns>
    [Fact]
    public async Task Serialization_failure_releases_the_granted_claim()
    {
        var store = new RecordingSettlementStore();
        var provider = BuildIdempotencyProvider(store);

        var act = async () => await provider.GetRequiredService<ICommandMediator>()
            .SendAsync(new CyclicReceiptCommand { Reference = "cycle-1" }).ConfigureAwait(false);

        await act.Should().ThrowAsync<MessageSerializationException>().ConfigureAwait(false);
        store.ReleaseCalls.Should().ContainSingle().Which.Key.Should().Contain("cycle-1");
        store.ReleaseCalls.Should().ContainSingle().Which.ClaimToken.Should().Be(store.GrantedTokens[0]);
    }

    /// <summary>
    ///     Verifies that a claim whose completion throws is released with its granted token.
    /// </summary>
    /// <returns>A task that completes when the assertions finish.</returns>
    [Fact]
    public async Task Completion_failure_releases_the_granted_claim()
    {
        var store = new RecordingSettlementStore { CompleteThrows = true };
        var provider = BuildIdempotencyProvider(store);

        var act = async () => await provider.GetRequiredService<ICommandMediator>()
            .SendAsync(new PlainReceiptCommand { Reference = "plain-1" }).ConfigureAwait(false);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("store unavailable").ConfigureAwait(false);
        store.ReleaseCalls.Should().ContainSingle().Which.Key.Should().Contain("plain-1");
        store.ReleaseCalls.Should().ContainSingle().Which.ClaimToken.Should().Be(store.GrantedTokens[0]);
    }

    /// <summary>
    ///     Builds a provider registering the throwing-commit unit of work and its command.
    /// </summary>
    /// <param name="recorder">The recorder shared with the unit of work.</param>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildCommitProvider(CommitRecorder recorder)
    {
        var services = new ServiceCollection();
        services.AddSingleton(recorder);

        return services
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });

                registry.AddCommands(builder =>
                {
                    builder.Register<CommitProbeCommand>();
                    builder.Register<CommitProbeCommandHandler>();
                    builder.UseUnitOfWork<ThrowingCommitUnitOfWork>();
                });
            })
            .BuildServiceProvider();
    }

    /// <summary>
    ///     Builds a provider registering idempotency with the given store and the receipt commands.
    /// </summary>
    /// <param name="store">The store shared with the test.</param>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildIdempotencyProvider(RecordingSettlementStore store)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IIdempotencyStore>(store);

        return services
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });

                registry.AddCommands(builder =>
                {
                    builder.Register<CyclicReceiptCommand>();
                    builder.Register<CyclicReceiptCommandHandler>();
                    builder.Register<CyclicReceiptCommandDefinition>();
                    builder.Register<PlainReceiptCommand>();
                    builder.Register<PlainReceiptCommandHandler>();
                    builder.Register<PlainReceiptCommandDefinition>();
                    builder.EnableIdempotency();
                });
            })
            .BuildServiceProvider();
    }

    /// <summary>
    ///     Records the unit-of-work boundary calls in order.
    /// </summary>
    private sealed class CommitRecorder
    {
        /// <summary>
        ///     Gets the recorded boundary events, in call order.
        /// </summary>
        public ConcurrentQueue<string> Events { get; } = new();
    }

    /// <summary>
    ///     A unit of work whose commit always fails after it began a transaction.
    /// </summary>
    private sealed class ThrowingCommitUnitOfWork : IUnitOfWork, IUnitOfWorkBoundary
    {
        /// <summary>
        ///     The recorder shared with the test.
        /// </summary>
        private readonly CommitRecorder _recorder;

        /// <summary>
        ///     Initializes a new instance of the <see cref="ThrowingCommitUnitOfWork" /> class.
        /// </summary>
        /// <param name="recorder">The recorder shared with the test.</param>
        public ThrowingCommitUnitOfWork(CommitRecorder recorder)
        {
            ArgumentNullException.ThrowIfNull(recorder);
            _recorder = recorder;
        }

        /// <inheritdoc />
        public Task BeginAsync(CancellationToken cancellationToken = default)
        {
            _recorder.Events.Enqueue("begin");
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException("commit failed");
        }

        /// <inheritdoc />
        public Task RollbackAsync(CancellationToken cancellationToken = default)
        {
            _recorder.Events.Enqueue("rollback");
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     A command sent through the throwing-commit unit of work.
    /// </summary>
    private sealed class CommitProbeCommand : ICommand;

    /// <summary>
    ///     Handles <see cref="CommitProbeCommand" /> without doing work the test would need to undo.
    /// </summary>
    private sealed class CommitProbeCommandHandler : ICommandHandler<CommitProbeCommand>
    {
        /// <inheritdoc />
        public Task HandleAsync(CommitProbeCommand message, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(message);
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     A result that references itself, so the default serializer cannot write it.
    /// </summary>
    private sealed class CyclicReceipt
    {
        /// <summary>
        ///     Gets or sets the receipt this receipt references, which the handler sets to itself.
        /// </summary>
        public CyclicReceipt? Self { get; set; }
    }

    /// <summary>
    ///     A replayable command whose handler returns a result the serializer cannot write.
    /// </summary>
    private sealed class CyclicReceiptCommand : ICommand<CyclicReceipt>
    {
        /// <summary>
        ///     Gets or sets the reference the idempotency key is projected from.
        /// </summary>
        public string Reference { get; set; } = string.Empty;
    }

    /// <summary>
    ///     Declares a replayable idempotency key for <see cref="CyclicReceiptCommand" />.
    /// </summary>
    private sealed class CyclicReceiptCommandDefinition : IIdempotencyDefinition<CyclicReceiptCommand>
    {
        /// <inheritdoc />
        public IdempotencyDeclaration Idempotency =>
            IdempotencyDeclaration.KeyedBy<CyclicReceiptCommand>(command => command.Reference)
                with
            { ReplayResult = true };
    }

    /// <summary>
    ///     Produces the cyclic receipt the settlement cannot serialize.
    /// </summary>
    private sealed class CyclicReceiptCommandHandler : ICommandHandler<CyclicReceiptCommand, CyclicReceipt>
    {
        /// <inheritdoc />
        public Task<CyclicReceipt> HandleAsync(CyclicReceiptCommand message, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(message);

            var receipt = new CyclicReceipt();
            receipt.Self = receipt;
            return Task.FromResult(receipt);
        }
    }

    /// <summary>
    ///     A command whose settlement the store double refuses to complete.
    /// </summary>
    private sealed class PlainReceiptCommand : ICommand<string>
    {
        /// <summary>
        ///     Gets or sets the reference the idempotency key is projected from.
        /// </summary>
        public string Reference { get; set; } = string.Empty;
    }

    /// <summary>
    ///     Declares a replayable idempotency key for <see cref="PlainReceiptCommand" />.
    /// </summary>
    private sealed class PlainReceiptCommandDefinition : IIdempotencyDefinition<PlainReceiptCommand>
    {
        /// <inheritdoc />
        public IdempotencyDeclaration Idempotency =>
            IdempotencyDeclaration.KeyedBy<PlainReceiptCommand>(command => command.Reference)
                with
            { ReplayResult = true };
    }

    /// <summary>
    ///     Produces a plain receipt value.
    /// </summary>
    private sealed class PlainReceiptCommandHandler : ICommandHandler<PlainReceiptCommand, string>
    {
        /// <inheritdoc />
        public Task<string> HandleAsync(PlainReceiptCommand message, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(message);
            return Task.FromResult("receipt");
        }
    }

    /// <summary>
    ///     An idempotency store double that grants every claim and records its settlements.
    /// </summary>
    private sealed class RecordingSettlementStore : IIdempotencyStore
    {
        /// <summary>
        ///     Gets or sets a value indicating whether completion throws instead of recording the key applied.
        /// </summary>
        public bool CompleteThrows { get; set; }

        /// <summary>
        ///     Gets the tokens granted to claimants, in grant order.
        /// </summary>
        public List<string> GrantedTokens { get; } = [];

        /// <summary>
        ///     Gets the releases the store received, in call order.
        /// </summary>
        public List<(string Key, string ClaimToken)> ReleaseCalls { get; } = [];

        /// <inheritdoc />
        public Task<IdempotencyClaim> TryClaimAsync(string key, string? fingerprint, CancellationToken cancellationToken = default)
        {
            var token = Guid.NewGuid().ToString("N");
            GrantedTokens.Add(token);
            return Task.FromResult(IdempotencyClaim.Granted(token));
        }

        /// <inheritdoc />
        public Task CompleteAsync(string key, string claimToken, string? payload, CancellationToken cancellationToken = default)
        {
            if (CompleteThrows)
            {
                throw new InvalidOperationException("store unavailable");
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task ReleaseAsync(string key, string claimToken, CancellationToken cancellationToken = default)
        {
            ReleaseCalls.Add((key, claimToken));
            return Task.CompletedTask;
        }
    }
}
