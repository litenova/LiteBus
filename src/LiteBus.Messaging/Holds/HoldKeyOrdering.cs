using System;
using System.Collections.Generic;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Messaging.Holds;

/// <summary>
///     Orders hold keys into the canonical acquisition order that prevents deadlocks on multi-key commands.
/// </summary>
/// <remarks>
///     <para>
///         Every holder acquires the same keys in the same order, so two commands sharing keys can never wait on each
///         other in opposite orders. Keys sort by ascending ordinal comparison of <see cref="HoldKey.Key" />, with an
///         <see cref="HoldMode.Exclusive" /> entry sorting before a <see cref="HoldMode.Shared" /> entry on the same
///         key.
///     </para>
///     <para>
///         Repeated entries for one key collapse to a single entry, keeping the exclusive mode when the declaration
///         asked for both: an exclusive hold already excludes what a shared hold excludes, so acquiring both would
///         only risk a self-deadlock on reentry.
///     </para>
/// </remarks>
internal static class HoldKeyOrdering
{
    internal static IReadOnlyList<HoldKey> Order(IReadOnlyList<HoldKey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);

        if (keys.Count == 0)
        {
            return [];
        }

        var sorted = new List<HoldKey>(keys.Count);

        foreach (var key in keys)
        {
            ArgumentNullException.ThrowIfNull(key);
            sorted.Add(key);
        }

        sorted.Sort(CompareHoldKeys);

        var ordered = new List<HoldKey>(sorted.Count);

        foreach (var key in sorted)
        {
            if (ordered.Count > 0 && string.Equals(ordered[^1].Key, key.Key, StringComparison.Ordinal))
            {
                continue;
            }

            ordered.Add(key);
        }

        return ordered;
    }

    private static int CompareHoldKeys(HoldKey left, HoldKey right)
    {
        var byKey = string.CompareOrdinal(left.Key, right.Key);

        if (byKey != 0)
        {
            return byKey;
        }

        return Rank(left.Mode).CompareTo(Rank(right.Mode));

        static int Rank(HoldMode mode)
        {
            return mode == HoldMode.Exclusive ? 0 : 1;
        }
    }
}
