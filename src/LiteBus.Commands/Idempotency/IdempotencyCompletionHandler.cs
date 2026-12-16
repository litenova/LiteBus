using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Commands.Abstractions;
using LiteBus.Commands.UnitOfWork;
using LiteBus.Messaging.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiteBus.Commands.Idempotency;

/// <summary>
///     Settles the idempotency claim a command took, once the mediation has ended.
/// </summary>
/// <remarks>
///     <para>
///         Registered by <c>EnableIdempotency</c>. It marks the key applied when the command succeeded and releases it
///         otherwise, so a transient failure does not burn the key and turn the retry into a false repeat.
///     </para>
///     <para>
///         It runs at <see cref="HandlerPriorities.Persistence" />, inside the reserved window, which puts it before an
///         application's commit at <see cref="HandlerPriorities.UnitOfWork" />. A store writing through the same unit of
///         work therefore has its settle staged into the transaction that applies the change, which is what makes the
///         key and the work atomic.
///     </para>
///     <para>
///         A store that commits its own writes, separately from the application's unit of work (see
///         <see cref="ISeparatelyCommittedIdempotencyStore" />), is settled after the commit instead of here: on
///         success this handler records a <see cref="PendingIdempotencySettlement" /> in the execution-context data for
///         the unit-of-work step, which completes the key after <see cref="IUnitOfWork.CommitAsync" /> returns and
///         releases it when the commit throws. Completing here would leave the key marked complete with no data behind
///         it when the commit throws, and the caller's retry would be answered as a repeat. A non-success outcome still
///         releases the claim here, and a marked store with no unit of work registered settles here as well, because
///         there is no commit to wait for.
///     </para>
///     <para>
///         Inside a command batch it never settles per command, for any store. It adds a
///         <see cref="PendingIdempotencySettlement" /> to the <see cref="CommandBatchIdempotencyParticipant" />
///         instead, for every mediation that was granted a claim, whether the command passed or stopped the
///         batch. The batch completes the unmarked stores before its single commit and the marked stores after
///         it, and releases every pending claim on rollback, so the keys follow the batch outcome.
///     </para>
///     <para>
///         Only the claim the same mediation was granted is settled. The shortcut records each granted key as a
///         <see cref="ClaimedIdempotencyKey" />, and without that record this handler returns: a denial, a validation
///         failure, a repeat answered from the store, and a claim denied as in-flight or mismatched all end here
///         holding nothing, so settling by recomputing the key would delete another delivery's in-flight claim. The
///         record carries the token fencing the grant, so a settle that arrives after a takeover is a no-op instead of
///         corrupting the new claimant.
///     </para>
///     <para>
///         The record also carries whether the declaration asked for the result to be replayed, so nothing here
///         re-runs the key or fingerprint selectors. A handler that mutates the message cannot turn its own success
///         into a resolution failure at settle time.
///     </para>
///     <para>
///         Outside a batch, anything but <see cref="MediationOutcome.Succeeded" /> releases the recorded key,
///         including <see cref="MediationOutcome.Answered" />. An answer after this mediation claimed means a later shortcut
///         answered, not a repeat, so the granted claim is released rather than leaked.
///     </para>
///     <para>
///         When serializing the result or completing the key throws, the granted claim is released with
///         <see cref="CancellationToken.None" /> before the exception is rethrown, so an immediate retry is not denied
///         as in flight. Inside a batch the same release runs when serialization throws, because no settlement reaches
///         the batch participant for the rollback to release. A release that also throws is logged and never replaces
///         the settlement exception.
///     </para>
/// </remarks>
[HandlerPriority(HandlerPriorities.Persistence)]
internal sealed class IdempotencyCompletionHandler : ICommandCompletionHandler
{
    /// <summary>
    ///     Holds the batch's deferred settlements while a command batch runs, or <see langword="null" /> when the
    ///     mediation runs outside a batch scope.
    /// </summary>
    private readonly CommandBatchIdempotencyParticipant? _batchParticipant;

    /// <summary>
    ///     The command module's unit-of-work registration, or <see langword="null" /> when no unit of work is registered.
    /// </summary>
    private readonly CommandUnitOfWorkRegistration? _unitOfWork;

    /// <summary>
    ///     Records a claim release that failed after its settlement threw, without failing the mediation further.
    /// </summary>
    private readonly ILogger<IdempotencyCompletionHandler> _logger;

    /// <summary>
    ///     Serializes the result recorded for replay.
    /// </summary>
    private readonly IMessageSerializer _serializer;

    /// <summary>
    ///     Remembers which keys have been applied.
    /// </summary>
    private readonly IIdempotencyStore _store;

    /// <summary>
    ///     Initializes a new instance of the <see cref="IdempotencyCompletionHandler" /> class.
    /// </summary>
    /// <param name="store">Remembers which keys have been applied.</param>
    /// <param name="serializer">Serializes the result recorded for replay.</param>
    /// <param name="unitOfWork">
    ///     The command module's unit-of-work registration, present only when <c>UseUnitOfWork</c> was called on the command
    ///     builder. A unit of work registered only on the query builder leaves it absent.
    /// </param>
    /// <param name="batchParticipant">
    ///     Holds the batch's deferred settlements while a command batch runs, or <see langword="null" /> when the
    ///     mediation runs outside a batch scope.
    /// </param>
    /// <param name="logger">Records a claim release that failed after its settlement threw, or <see langword="null" /> to discard it.</param>
    public IdempotencyCompletionHandler(
        IIdempotencyStore store,
        IMessageSerializer serializer,
        CommandUnitOfWorkRegistration? unitOfWork = null,
        CommandBatchIdempotencyParticipant? batchParticipant = null,
        ILogger<IdempotencyCompletionHandler>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(serializer);

        _store = store;
        _serializer = serializer;
        _unitOfWork = unitOfWork;
        _batchParticipant = batchParticipant;
        _logger = logger ?? NullLogger<IdempotencyCompletionHandler>.Instance;
    }

    /// <inheritdoc />
    public async Task HandleCompletionAsync(
        MessageCompletionContext<ICommand> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var executionContext = AmbientExecutionContext.GetCurrentOrDefault();

        if (executionContext is null || !executionContext.Data.TryGet<ClaimedIdempotencyKey>(out var claimed))
        {
            return;
        }

        if (_batchParticipant is not null && _batchParticipant.IsActive)
        {
            var batchShouldRelease = false;
            string? batchPayload = null;

            if (context.Outcome != MediationOutcome.Succeeded)
            {
                batchShouldRelease = true;
            }
            else
            {
#pragma warning disable CA1031 // The granted claim must be released whatever predicate evaluation or serialization threw, and the caller must still get that exception.
                try
                {
                    batchShouldRelease = ShouldReleaseSucceededClaim(executionContext, context.MessageResult);

                    if (!batchShouldRelease && claimed.ReplayResult && context.MessageResult is not null)
                    {
                        batchPayload = await _serializer.SerializeAsync(context.MessageResult, CancellationToken.None).ConfigureAwait(false);
                    }
                }
                catch (Exception)
                {
                    await TryReleaseClaimAsync(claimed).ConfigureAwait(false);
                    throw;
                }
#pragma warning restore CA1031
            }

            _batchParticipant.Add(new PendingIdempotencySettlement(claimed, context.Outcome, batchPayload, ReleaseClaim: batchShouldRelease));
            return;
        }

        if (context.Outcome != MediationOutcome.Succeeded)
        {
            await TryReleaseClaimAsync(claimed).ConfigureAwait(false);
            return;
        }

        bool shouldRelease;
        string? payload = null;

#pragma warning disable CA1031 // The granted claim must be released whatever predicate evaluation or serialization threw, and the caller must still get that exception.
        try
        {
            shouldRelease = ShouldReleaseSucceededClaim(executionContext, context.MessageResult);

            if (!shouldRelease && claimed.ReplayResult && context.MessageResult is not null)
            {
                payload = await _serializer.SerializeAsync(context.MessageResult, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            await TryReleaseClaimAsync(claimed).ConfigureAwait(false);
            throw;
        }
#pragma warning restore CA1031

        if (_store is ISeparatelyCommittedIdempotencyStore && _unitOfWork is not null)
        {
            executionContext.Data.Set(new PendingIdempotencySettlement(claimed, context.Outcome, payload, ReleaseClaim: shouldRelease));
            return;
        }

        if (shouldRelease)
        {
            await _store.ReleaseAsync(claimed.Value, claimed.ClaimToken, CancellationToken.None).ConfigureAwait(false);
            return;
        }

#pragma warning disable CA1031 // The granted claim must be released whatever completion threw, and the caller must still get that exception.
        try
        {
            await _store.CompleteAsync(claimed.Value, claimed.ClaimToken, payload, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            await TryReleaseClaimAsync(claimed).ConfigureAwait(false);
            throw;
        }
#pragma warning restore CA1031
    }

    /// <summary>
    ///     Determines whether a succeeded mediation opted out of completing its idempotency claim.
    /// </summary>
    /// <param name="executionContext">The execution context of the mediation in flight.</param>
    /// <param name="messageResult">The result produced by the mediation, or <see langword="null" /> when none was produced.</param>
    /// <returns>
    ///     <see langword="true" /> when the mediation requested claim release or matched the declaration's release
    ///     predicate; otherwise, <see langword="false" />.
    /// </returns>
    private static bool ShouldReleaseSucceededClaim(IExecutionContext executionContext, object? messageResult)
    {
        if (executionContext.IsIdempotencyClaimReleaseRequested())
        {
            return true;
        }

        if (executionContext.Data.TryGet<ClaimedIdempotencyPolicy>(out var policy)
            && policy.ReleaseClaimPredicate is { } predicate)
        {
            return predicate(messageResult);
        }

        return false;
    }

    /// <summary>
    ///     Releases a granted claim after a non-success outcome or settlement failure, logging any release failure.
    /// </summary>
    /// <param name="claimed">The granted claim to release.</param>
    /// <returns>A task representing the asynchronous release.</returns>
    /// <remarks>
    ///     A release that throws is logged and never crashes a non-success mediation or replaces the settlement exception
    ///     the caller must see. The key stays claimed until the store's claim timeout, after which a retry runs again.
    /// </remarks>
    private async Task TryReleaseClaimAsync(ClaimedIdempotencyKey claimed)
    {
#pragma warning disable CA1031 // A release failure must not replace the settlement exception, so it is logged and dropped.
        try
        {
            await _store.ReleaseAsync(claimed.Value, claimed.ClaimToken, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            IdempotencySettlementLogMessages.SettlementReleaseFailed(_logger, claimed.Value, exception);
        }
#pragma warning restore CA1031
    }
}
