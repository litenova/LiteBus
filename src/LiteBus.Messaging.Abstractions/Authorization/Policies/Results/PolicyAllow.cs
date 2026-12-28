namespace LiteBus.Messaging.Abstractions.Authorization;

/// <summary>
///     Permits the message to proceed.
/// </summary>
/// <remarks>
///     Returned as the shared <see cref="PolicyResult.Allow" /> value, so permitting an evaluation allocates nothing.
/// </remarks>
public sealed record PolicyAllow : PolicyResult
{
    /// <summary>
    ///     Creates the allow result.
    /// </summary>
    internal PolicyAllow()
    {
    }
}
