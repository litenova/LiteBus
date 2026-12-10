using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Holds;
using LiteBus.Testing;

namespace LiteBus.Mediator.UnitTests.Holds;

/// <summary>
///     Verifies that hold key ordering sorts ordinally by key, breaks ties with exclusive first, and collapses repeats.
/// </summary>
[Collection("Sequential")]
public sealed class HoldKeyOrderingTests : LiteBusTestBase
{
    /// <summary>
    ///     Verifies that no keys order to no keys.
    /// </summary>
    [Fact]
    public void No_keys_order_to_no_keys()
    {
        var ordered = HoldKeyOrdering.Order([]);

        ordered.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies that keys sort by ascending ordinal comparison rather than culture or case rules.
    /// </summary>
    [Fact]
    public void Keys_sort_by_ascending_ordinal_comparison()
    {
        var ordered = HoldKeyOrdering.Order(
        [
            new HoldKey("b", HoldMode.Shared),
            new HoldKey("A", HoldMode.Shared),
            new HoldKey("a", HoldMode.Shared),
        ]);

        ordered.Should().HaveCount(3);
        ordered[0].Key.Should().Be("A");
        ordered[1].Key.Should().Be("a");
        ordered[2].Key.Should().Be("b");
    }

    /// <summary>
    ///     Verifies that repeated entries for one key collapse to the exclusive mode.
    /// </summary>
    [Fact]
    public void Repeated_entries_for_one_key_collapse_to_exclusive()
    {
        var ordered = HoldKeyOrdering.Order(
        [
            new HoldKey("ledger", HoldMode.Shared),
            new HoldKey("ledger", HoldMode.Exclusive),
        ]);

        var single = ordered.Should().ContainSingle().Which;
        single.Key.Should().Be("ledger");
        single.Mode.Should().Be(HoldMode.Exclusive);
    }

    /// <summary>
    ///     Verifies that identical entries collapse to one entry.
    /// </summary>
    [Fact]
    public void Identical_entries_collapse_to_one_entry()
    {
        var ordered = HoldKeyOrdering.Order(
        [
            new HoldKey("ledger", HoldMode.Shared),
            new HoldKey("ledger", HoldMode.Shared),
        ]);

        ordered.Should().HaveCount(1);
    }

    /// <summary>
    ///     Verifies that a missing key list fails fast instead of ordering nothing.
    /// </summary>
    [Fact]
    public void A_missing_key_list_fails_fast()
    {
        var act = () => HoldKeyOrdering.Order(null!);

        act.Should().Throw<ArgumentNullException>();
    }
}
