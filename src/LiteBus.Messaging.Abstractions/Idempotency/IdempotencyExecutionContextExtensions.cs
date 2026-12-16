using System;
using System.ComponentModel;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Extension methods on <see cref="IExecutionContext" /> for controlling idempotency claim settlement during a
///     mediation.
/// </summary>
public static class IdempotencyExecutionContextExtensions
{
    /// <summary>
    ///     Requests that the active idempotency claim for this mediation be released rather than marked applied, even
    ///     when the mediation ends with <see cref="MediationOutcome.Succeeded" />.
    /// </summary>
    /// <param name="context">The execution context of the mediation in flight.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     <para>
    ///         Use this when a handler must commit durable state (for example recording a pending reconciliation
    ///         attempt after a gateway timeout) and return a normal result without permanently locking the idempotency
    ///         key to that transient result.
    ///     </para>
    ///     <para>
    ///         Unlike throwing an exception, this preserves <see cref="MediationOutcome.Succeeded" /> so the unit of
    ///         work commits normally. For stores implementing <see cref="ISeparatelyCommittedIdempotencyStore" /> with
    ///         a unit of work, LiteBus releases the claim after the commit completes so concurrent retries cannot
    ///         observe uncommitted state. Calling this when no idempotency claim was granted is a safe no-op.
    ///     </para>
    /// </remarks>
    public static void ReleaseIdempotencyClaim(this IExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Data.Set(IdempotencyClaimReleaseRequest.Instance);
    }

    /// <summary>
    ///     Determines whether <see cref="ReleaseIdempotencyClaim" /> was called for the supplied execution context.
    /// </summary>
    /// <param name="context">The execution context of the mediation in flight.</param>
    /// <returns>
    ///     <see langword="true" /> when the mediation requested releasing its idempotency claim; otherwise,
    ///     <see langword="false" />.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="context" /> is <see langword="null" />.</exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool IsIdempotencyClaimReleaseRequested(this IExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Data.Contains<IdempotencyClaimReleaseRequest>();
    }

    /// <summary>
    ///     Marker stored in <see cref="IExecutionContext.Data" /> when a mediation requests releasing its active
    ///     idempotency claim on success.
    /// </summary>
    private sealed class IdempotencyClaimReleaseRequest
    {
        /// <summary>
        ///     Gets the shared marker instance stored in execution-context data.
        /// </summary>
        internal static IdempotencyClaimReleaseRequest Instance { get; } = new();

        /// <summary>
        ///     Initializes a new instance of the <see cref="IdempotencyClaimReleaseRequest" /> class.
        /// </summary>
        private IdempotencyClaimReleaseRequest()
        {
        }
    }
}
