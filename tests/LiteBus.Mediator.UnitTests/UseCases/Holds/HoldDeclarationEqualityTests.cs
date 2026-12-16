using System;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Mediator.UnitTests.UseCases.Holds;

/// <summary>
///     Verifies that hold declarations built the same way compare equal even though each factory call allocates a
///     fresh key selector delegate.
/// </summary>
public sealed class HoldDeclarationEqualityTests
{
    /// <summary>
    ///     Verifies that two empty declarations are equal and hash alike.
    /// </summary>
    [Fact]
    public void None_declarations_are_equal()
    {
        HoldDeclaration.None().Should().Be(HoldDeclaration.None());
        HoldDeclaration.None().GetHashCode().Should().Be(HoldDeclaration.None().GetHashCode());
        HoldDeclaration.None().Equals(HoldDeclaration.None()).Should().BeTrue();
    }

    /// <summary>
    ///     Verifies that two shared declarations over the same key projection are equal and hash alike.
    /// </summary>
    [Fact]
    public void Shared_declarations_built_the_same_way_are_equal()
    {
        var first = HoldDeclaration.Shared<HoldMessage>(message => message.Key);
        var second = HoldDeclaration.Shared<HoldMessage>(message => message.Key);

        first.Should().Be(second);
        first.Equals(second).Should().BeTrue();
        first.GetHashCode().Should().Be(second.GetHashCode());
    }

    /// <summary>
    ///     Verifies that two exclusive declarations over the same key projection are equal and hash alike.
    /// </summary>
    [Fact]
    public void Exclusive_declarations_built_the_same_way_are_equal()
    {
        var first = HoldDeclaration.Exclusive<HoldMessage>(message => message.Key);
        var second = HoldDeclaration.Exclusive<HoldMessage>(message => message.Key);

        first.Should().Be(second);
        first.GetHashCode().Should().Be(second.GetHashCode());
    }

    /// <summary>
    ///     Verifies that two multiple declarations with the same patience and conflict code are equal.
    /// </summary>
    [Fact]
    public void Multiple_declarations_built_the_same_way_are_equal()
    {
        var first = HoldDeclaration.Multiple<HoldMessage>(message => [new HoldKey(message.Key, HoldMode.Shared)]);
        var second = HoldDeclaration.Multiple<HoldMessage>(message => [new HoldKey(message.Key, HoldMode.Shared)]);

        first.Should().Be(second);
        first.GetHashCode().Should().Be(second.GetHashCode());
    }

    /// <summary>
    ///     Verifies that declarations of different kinds are not equal.
    /// </summary>
    [Fact]
    public void Declarations_of_different_kinds_are_not_equal()
    {
        var shared = HoldDeclaration.Shared<HoldMessage>(message => message.Key);
        var exclusive = HoldDeclaration.Exclusive<HoldMessage>(message => message.Key);
        var multiple = HoldDeclaration.Multiple<HoldMessage>(message => [new HoldKey(message.Key, HoldMode.Shared)]);

        shared.Equals(exclusive).Should().BeFalse();
        shared.Equals(multiple).Should().BeFalse();
        exclusive.Equals(multiple).Should().BeFalse();
        HoldDeclaration.None().Equals(shared).Should().BeFalse();
    }

    /// <summary>
    ///     Verifies that declarations differing only in patience or conflict code are not equal.
    /// </summary>
    [Fact]
    public void Declarations_with_different_patience_or_code_are_not_equal()
    {
        var shared = HoldDeclaration.Shared<HoldMessage>(message => message.Key);

        shared
            .Equals(HoldDeclaration.Shared<HoldMessage>(message => message.Key, patience: TimeSpan.FromSeconds(1)))
            .Should()
            .BeFalse();
        shared
            .Equals(HoldDeclaration.Shared<HoldMessage>(message => message.Key, conflictRefusalCode: "product.code"))
            .Should()
            .BeFalse();
    }

    /// <summary>
    ///     Verifies that an unchanged with copy stays equal and a copy with a different patience is not equal.
    /// </summary>
    [Fact]
    public void With_copies_follow_the_equality_rule()
    {
        var shared = HoldDeclaration.Shared<HoldMessage>(message => message.Key);

        (shared with { }).Should().Be(shared);
        (shared with { Patience = TimeSpan.FromSeconds(1) }).Equals(shared).Should().BeFalse();
    }

    private sealed record HoldMessage(string Key);
}
