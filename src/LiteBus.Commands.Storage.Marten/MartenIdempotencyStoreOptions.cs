using System;

namespace LiteBus.Commands.Storage.Marten;

/// <summary>
///     Holds the claim timeout for the Marten idempotency store.
/// </summary>
/// <remarks>
///     Assign properties through the <c>configure</c> action on
///     <see cref="CommandModuleBuilderMartenExtensions.UseMartenIdempotencyStore(CommandModuleBuilder, Action{MartenIdempotencyStoreOptions})" />.
/// </remarks>
public sealed class MartenIdempotencyStoreOptions
{
    /// <summary>
    ///     Blocks an unsettled claim key for this duration before another claimant may take it over.
    /// </summary>
    /// <value>
    ///     The default is five minutes. Must be positive. Keep it longer than the longest mediation that claims
    ///     through the store: a claimant that is still applying when its claim expires can lose the key to a
    ///     takeover, and its late settle is then a no-op while the new claimant's work runs on.
    /// </value>
    public TimeSpan ClaimTimeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    ///     Validates the configured values before the store is built.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="ClaimTimeout" /> is zero or negative.</exception>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ClaimTimeout, TimeSpan.Zero);
    }
}
