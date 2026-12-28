using System;

namespace LiteBus.Testing;

/// <summary>
///     Supplies a controllable UTC clock for deterministic inbox, outbox, and storage tests.
/// </summary>
/// <remarks>
///     All members are thread-safe, so a test thread may advance the clock while processor passes read it.
/// </remarks>
public sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _utcNow;

    private readonly object _sync = new();

    /// <summary>
    ///     Creates a clock whose current UTC time is <paramref name="initial" />.
    /// </summary>
    /// <param name="initial">The UTC timestamp the clock starts from.</param>
    public ManualTimeProvider(DateTimeOffset initial)
    {
        _utcNow = initial;
    }

    /// <summary>
    ///     Moves the current UTC timestamp forward by <paramref name="amount" />.
    /// </summary>
    /// <param name="amount">The duration added to the current UTC timestamp.</param>
    public void Advance(TimeSpan amount)
    {
        lock (_sync)
        {
            _utcNow = _utcNow.Add(amount);
        }
    }

    /// <summary>
    ///     Replaces the current UTC timestamp with <paramref name="value" />.
    /// </summary>
    /// <param name="value">The timestamp that replaces the current UTC timestamp.</param>
    public void SetUtcNow(DateTimeOffset value)
    {
        lock (_sync)
        {
            _utcNow = value;
        }
    }

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow()
    {
        lock (_sync)
        {
            return _utcNow;
        }
    }
}
