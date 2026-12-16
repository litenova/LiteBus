using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Mediator.UnitTests.UseCases.Authorization;

/// <summary>
///     Regression tests for the system policy identity rule, the disjunction fault priority, and combinator
///     value equality.
/// </summary>
[Collection("Sequential")]
public sealed class MessagePolicyRegressionTests
{
    /// <summary>
    ///     Verifies that a system identity passes the system policy.
    /// </summary>
    [Fact]
    public async Task System_allows_a_system_identity()
    {
        var result = await MessagePolicy.System()
            .EvaluateAsync(ContextFor(new RegressionMessage("subject-1"), ExecutionIdentity.System), CancellationToken.None)
            .ConfigureAwait(false);

        result.Should().Be(PolicyResult.Allow);
    }

    /// <summary>
    ///     Verifies that an anonymous identity fails the system policy with the forbidden code.
    /// </summary>
    [Fact]
    public async Task System_denies_an_anonymous_identity()
    {
        var result = await MessagePolicy.System()
            .EvaluateAsync(ContextFor(new RegressionMessage("subject-1"), ExecutionIdentity.Anonymous), CancellationToken.None)
            .ConfigureAwait(false);

        var deny = result.Should().BeOfType<PolicyDeny>().Subject;
        deny.Code.Should().Be(AuthorizationPolicyRefusalCodes.Forbidden);
    }

    /// <summary>
    ///     Verifies that a system identity carrying a principal fails the system policy.
    /// </summary>
    [Fact]
    public async Task System_denies_a_system_identity_with_a_principal()
    {
        var identity = new ExecutionIdentity
        {
            IsSystem = true,
            Principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "subject-1")], "test")),
        };

        var result = await MessagePolicy.System()
            .EvaluateAsync(ContextFor(new RegressionMessage("subject-1"), identity), CancellationToken.None)
            .ConfigureAwait(false);

        var deny = result.Should().BeOfType<PolicyDeny>().Subject;
        deny.Code.Should().Be(AuthorizationPolicyRefusalCodes.Forbidden);
    }

    /// <summary>
    ///     Verifies that a disjunction returns the first fault ahead of a denial in either branch order.
    /// </summary>
    [Fact]
    public async Task Any_returns_the_first_fault_ahead_of_a_denial()
    {
        var denyFirst = await MessagePolicy.Any(
                MessagePolicy.Deny("the first refusal"),
                MessagePolicy.Permission("vaults.open"))
            .EvaluateAsync(ContextFor(new RegressionMessage("subject-1"), SignedInIdentity()), CancellationToken.None)
            .ConfigureAwait(false);

        var faultFirst = await MessagePolicy.Any(
                MessagePolicy.Permission("vaults.open"),
                MessagePolicy.Deny("the first refusal"))
            .EvaluateAsync(ContextFor(new RegressionMessage("subject-1"), SignedInIdentity()), CancellationToken.None)
            .ConfigureAwait(false);

        var denyFirstFault = denyFirst.Should().BeOfType<PolicyFault>().Subject;
        denyFirstFault.Code.Should().Be(AuthorizationPolicyRefusalCodes.PermissionLookupMissing);

        var faultFirstFault = faultFirst.Should().BeOfType<PolicyFault>().Subject;
        faultFirstFault.Code.Should().Be(AuthorizationPolicyRefusalCodes.PermissionLookupMissing);
    }

    /// <summary>
    ///     Verifies that a disjunction still returns the first denial when no branch faults.
    /// </summary>
    [Fact]
    public async Task Any_returns_the_first_denial_when_no_branch_faults()
    {
        var result = await MessagePolicy.Any(
                MessagePolicy.Deny("the first refusal"),
                MessagePolicy.Deny("the second refusal"))
            .EvaluateAsync(ContextFor(new RegressionMessage("subject-1"), SignedInIdentity()), CancellationToken.None)
            .ConfigureAwait(false);

        var deny = result.Should().BeOfType<PolicyDeny>().Subject;
        deny.Reason.Should().Be("the first refusal");
    }

    /// <summary>
    ///     Verifies that a disjunction still allows when a branch allows after a fault.
    /// </summary>
    [Fact]
    public async Task Any_allows_when_a_branch_allows_after_a_fault()
    {
        var result = await MessagePolicy.Any(
                MessagePolicy.Permission("vaults.open"),
                MessagePolicy.Allow())
            .EvaluateAsync(ContextFor(new RegressionMessage("subject-1"), SignedInIdentity()), CancellationToken.None)
            .ConfigureAwait(false);

        result.Should().Be(PolicyResult.Allow);
    }

    /// <summary>
    ///     Verifies that two separately built conjunctions over the same inner policies are equal and hash alike.
    /// </summary>
    [Fact]
    public void All_policies_built_the_same_way_are_equal()
    {
        var first = MessagePolicy.All(MessagePolicy.SignedIn(), MessagePolicy.Permission("vaults.open"));
        var second = MessagePolicy.All(MessagePolicy.SignedIn(), MessagePolicy.Permission("vaults.open"));

        first.Equals(second).Should().BeTrue();
        ((object) first).Equals(second).Should().BeTrue();
        (first == second).Should().BeTrue();
        first.GetHashCode().Should().Be(second.GetHashCode());

        MessagePolicy.All(MessagePolicy.Permission("vaults.open"), MessagePolicy.SignedIn())
            .Equals(first)
            .Should()
            .BeFalse();
        MessagePolicy.All(MessagePolicy.Permission("vaults.seal"))
            .Equals(first)
            .Should()
            .BeFalse();
        MessagePolicy.Any(MessagePolicy.SignedIn(), MessagePolicy.Permission("vaults.open"))
            .Equals(first)
            .Should()
            .BeFalse();
    }

    /// <summary>
    ///     Verifies that two separately built disjunctions over the same inner policies are equal and hash alike,
    ///     including a nested combinator.
    /// </summary>
    [Fact]
    public void Any_policies_built_the_same_way_are_equal()
    {
        var first = MessagePolicy.Any(
            MessagePolicy.All(MessagePolicy.SignedIn(), MessagePolicy.Allow()),
            MessagePolicy.Permission("vaults.open"));
        var second = MessagePolicy.Any(
            MessagePolicy.All(MessagePolicy.SignedIn(), MessagePolicy.Allow()),
            MessagePolicy.Permission("vaults.open"));

        first.Equals(second).Should().BeTrue();
        ((object) first).Equals(second).Should().BeTrue();
        (first == second).Should().BeTrue();
        first.GetHashCode().Should().Be(second.GetHashCode());

        MessagePolicy.Any(MessagePolicy.Permission("vaults.open"))
            .Equals(first)
            .Should()
            .BeFalse();
        MessagePolicy.All(MessagePolicy.SignedIn(), MessagePolicy.Allow())
            .Equals(first)
            .Should()
            .BeFalse();
    }

    /// <summary>
    ///     Verifies that empty combinators built separately are equal.
    /// </summary>
    [Fact]
    public void Empty_combinators_built_separately_are_equal()
    {
        MessagePolicy.All().Equals(MessagePolicy.All()).Should().BeTrue();
        MessagePolicy.Any().Equals(MessagePolicy.Any()).Should().BeTrue();
        MessagePolicy.All().GetHashCode().Should().Be(MessagePolicy.All().GetHashCode());
        MessagePolicy.Any().GetHashCode().Should().Be(MessagePolicy.Any().GetHashCode());
        MessagePolicy.All().Equals(MessagePolicy.Any()).Should().BeFalse();
    }

    private static AuthorizationContext ContextFor(object message, ExecutionIdentity identity)
    {
        return new AuthorizationContext(
            message,
            message.GetType(),
            identity,
            new ServiceCollection().BuildServiceProvider(),
            new DateTimeOffset(2026, 11, 18, 12, 0, 0, TimeSpan.Zero));
    }

    private static ExecutionIdentity SignedInIdentity()
    {
        return ExecutionIdentity.For(
            new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "subject-1")], "test")));
    }

    private sealed record RegressionMessage(string SubjectId);
}
