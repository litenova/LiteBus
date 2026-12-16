using System;

namespace LiteBus.Commands.Idempotency;

/// <summary>
///     Records the idempotency settlement policy captured when a mediation was granted its claim.
/// </summary>
/// <param name="ReleaseClaimPredicate">
///     The predicate that decides whether a succeeded mediation should release its claim instead of marking the key
///     applied, or <see langword="null" /> when no predicate was declared.
/// </param>
internal sealed record ClaimedIdempotencyPolicy(Func<object?, bool>? ReleaseClaimPredicate);
