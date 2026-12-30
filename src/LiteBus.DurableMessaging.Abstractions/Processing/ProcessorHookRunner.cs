using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions.Processing;

/// <summary>
///     Invokes orchestration processor envelope hooks around a durable dispatch.
/// </summary>
/// <remarks>
///     One copy serves both axes because both take an <see cref="IProcessorEnvelope" /> rather than an axis envelope,
///     so the runner never learns which axis it is serving. Each caller adapts its envelope once per dispatch and
///     passes the result through every phase, rather than adapting again in each of them.
/// </remarks>
internal static class ProcessorHookRunner
{
    internal static async Task RunBeforeDispatchAsync(
        IReadOnlyList<IProcessorEnvelopeHook> hooks,
        IProcessorEnvelope envelope,
        CancellationToken cancellationToken)
    {
        foreach (var hook in hooks)
        {
            await hook.BeforeDispatchAsync(envelope, cancellationToken).ConfigureAwait(false);
        }
    }

    internal static void RunPrepareDispatchScope(
        IReadOnlyList<IProcessorEnvelopeHook> hooks,
        IProcessorEnvelope envelope)
    {
        foreach (var hook in hooks)
        {
            hook.PrepareDispatchScope(envelope);
        }
    }

    /// <summary>
    ///     Determines whether every hook permits the axis dispatcher to run.
    /// </summary>
    /// <param name="hooks">The registered orchestration hooks.</param>
    /// <param name="envelope">The leased envelope being dispatched.</param>
    /// <returns><see langword="true" /> when every hook permits dispatch; otherwise, <see langword="false" />.</returns>
    /// <remarks>
    ///     Every hook is asked even once one has declined, because a hook may be establishing state it expects to
    ///     release in <see cref="RunAbandonDispatchScopes" />.
    /// </remarks>
    internal static bool ShouldDispatch(
        IReadOnlyList<IProcessorEnvelopeHook> hooks,
        IProcessorEnvelope envelope)
    {
        var shouldDispatch = true;

        foreach (var hook in hooks)
        {
            shouldDispatch &= hook.ShouldDispatch(envelope);
        }

        return shouldDispatch;
    }

    /// <summary>
    ///     Releases hook-owned dispatch state after dispatch or after-dispatch processing stops on a failure.
    /// </summary>
    /// <param name="hooks">The registered orchestration hooks.</param>
    /// <param name="envelope">The leased envelope being dispatched.</param>
    /// <remarks>
    ///     Every hook runs even when an earlier hook throws, so one failing hook cannot leak another hook's
    ///     correlation gate or scope. After all hooks run, the first failure is rethrown with its original stack
    ///     trace when exactly one hook failed, or wrapped in an <see cref="AggregateException" /> when several
    ///     failed. The catch stays broad because hooks are application-owned implementations whose failure types the
    ///     runner cannot enumerate.
    /// </remarks>
    internal static void RunAbandonDispatchScopes(
        IReadOnlyList<IProcessorEnvelopeHook> hooks,
        IProcessorEnvelope envelope)
    {
        List<Exception>? failures = null;

        foreach (var hook in hooks)
        {
#pragma warning disable CA1031 // Hooks are application-owned; every failure type must still release later hooks.
            try
            {
                hook.AbandonDispatchScope(envelope);
            }
            catch (Exception exception)
            {
                failures ??= [];
                failures.Add(exception);
            }
#pragma warning restore CA1031
        }

        if (failures is null)
        {
            return;
        }

        if (failures.Count > 1)
        {
            throw new AggregateException(failures);
        }

        ExceptionDispatchInfo.Capture(failures[0]).Throw();
    }

    internal static async Task RunAfterDispatchAsync(
        IReadOnlyList<IProcessorEnvelopeHook> hooks,
        IProcessorEnvelope envelope,
        CancellationToken cancellationToken)
    {
        foreach (var hook in hooks)
        {
            await hook.AfterDispatchAsync(envelope, cancellationToken).ConfigureAwait(false);
        }
    }
}
