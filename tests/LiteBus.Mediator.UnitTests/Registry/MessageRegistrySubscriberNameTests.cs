using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Registry;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Testing;

namespace LiteBus.Mediator.UnitTests.Registry;

/// <summary>
///     Verifies that an explicit subscriber name passed at registration is carried on the handler descriptor,
///     that conflicting registrations fail, and that invalid names fail with the subscriber-name exception.
/// </summary>
public sealed class MessageRegistrySubscriberNameTests : LiteBusTestBase
{
    /// <summary>
    ///     A 201 character name, one past the 200 character limit.
    /// </summary>
    private const string OverlongSubscriberName =
        "aaaaaaaaaa" + "aaaaaaaaaa" + "aaaaaaaaaa" + "aaaaaaaaaa" + "aaaaaaaaaa" +
        "aaaaaaaaaa" + "aaaaaaaaaa" + "aaaaaaaaaa" + "aaaaaaaaaa" + "aaaaaaaaaa" +
        "aaaaaaaaaa" + "aaaaaaaaaa" + "aaaaaaaaaa" + "aaaaaaaaaa" + "aaaaaaaaaa" +
        "aaaaaaaaaa" + "aaaaaaaaaa" + "aaaaaaaaaa" + "aaaaaaaaaa" + "aaaaaaaaaa" + "a";

    /// <summary>
    ///     Verifies that an explicit name is carried on the built descriptor and resolves for delivery matching.
    /// </summary>
    [Fact]
    public void Register_WithExplicitSubscriberName_CarriesNameOnDescriptor()
    {
        var registry = new MessageRegistry();
        registry.Register(typeof(SubscriberNameProbeHandler), "ledger.entries");

        var descriptor = registry.Find(typeof(SubscriberNameProbeMessage))!
            .Handlers.Should().ContainSingle().Subject;

        descriptor.HandlerType.Should().Be<SubscriberNameProbeHandler>();
        descriptor.SubscriberName.Should().Be("ledger.entries");
        SubscriberNames.Resolve(descriptor).Should().Be("ledger.entries");
        SubscriberNames.Matches(descriptor, "ledger.entries").Should().BeTrue();
        SubscriberNames.Matches(descriptor, typeof(SubscriberNameProbeHandler).FullName).Should().BeTrue();
        SubscriberNames.Matches(descriptor, "ledger.other").Should().BeFalse();
    }

    /// <summary>
    ///     Verifies that registering the same handler type twice with the same name is a no-op.
    /// </summary>
    [Fact]
    public void Register_SameTypeTwiceWithSameName_IsNoOp()
    {
        var registry = new MessageRegistry();
        registry.Register(typeof(SubscriberNameProbeHandler), "ledger.entries");

        var act = () => registry.Register(typeof(SubscriberNameProbeHandler), "ledger.entries");

        act.Should().NotThrow();
        registry.Find(typeof(SubscriberNameProbeMessage))!
            .Handlers.Should().ContainSingle()
            .Which.SubscriberName.Should().Be("ledger.entries");
    }

    /// <summary>
    ///     Verifies that registering the same handler type twice with different names fails naming both names.
    /// </summary>
    [Fact]
    public void Register_SameTypeTwiceWithDifferentNames_ThrowsNamingBothNames()
    {
        var registry = new MessageRegistry();
        registry.Register(typeof(SubscriberNameProbeHandler), "ledger.entries");

        var act = () => registry.Register(typeof(SubscriberNameProbeHandler), "ledger.other");

        act.Should()
            .Throw<LiteBusConfigurationException>()
            .WithMessage("*ledger.entries*ledger.other*");
    }

    /// <summary>
    ///     Verifies that adding an explicit name to a handler type already registered without one fails.
    /// </summary>
    [Fact]
    public void Register_WithNameAfterPlainRegistration_Throws()
    {
        var registry = new MessageRegistry();
        registry.Register(typeof(SubscriberNameProbeHandler));

        var act = () => registry.Register(typeof(SubscriberNameProbeHandler), "ledger.entries");

        act.Should()
            .Throw<LiteBusConfigurationException>()
            .WithMessage("*without an explicit subscriber name*");
    }

    /// <summary>
    ///     Verifies that a name longer than the limit fails registration with the subscriber-name exception.
    /// </summary>
    [Fact]
    public void Register_WithOverlongName_ThrowsForLength()
    {
        var registry = new MessageRegistry();

        var act = () => registry.Register(typeof(SubscriberNameProbeHandler), OverlongSubscriberName);

        act.Should()
            .Throw<LiteBusConfigurationException>()
            .WithMessage("*at most 200 characters*");
    }

    /// <summary>
    ///     Verifies that a blank name fails registration with the subscriber-name exception.
    /// </summary>
    [Fact]
    public void Register_WithBlankName_ThrowsForEmpty()
    {
        var registry = new MessageRegistry();

        var act = () => registry.Register(typeof(SubscriberNameProbeHandler), string.Empty);

        act.Should()
            .Throw<LiteBusConfigurationException>()
            .WithMessage("*non-empty*");
    }

    /// <summary>
    ///     Verifies that a handler carrying the attribute keeps its declared name when registered without an explicit name.
    /// </summary>
    [Fact]
    public void Register_AttributedHandlerWithoutExplicitName_KeepsAttributeName()
    {
        var registry = new MessageRegistry();
        registry.Register(typeof(AttributedProbeHandler));

        var descriptor = registry.Find(typeof(SubscriberNameProbeMessage))!
            .Handlers.Should().ContainSingle().Subject;

        descriptor.SubscriberName.Should().Be("billing.probe");
        SubscriberNames.Resolve(descriptor).Should().Be("billing.probe");
    }

    /// <summary>
    ///     Verifies that a handler with no name keeps the documented full type name fallback.
    /// </summary>
    [Fact]
    public void Register_PlainHandlerWithoutExplicitName_KeepsFullTypeNameFallback()
    {
        var registry = new MessageRegistry();
        registry.Register(typeof(SubscriberNameProbeHandler));

        var descriptor = registry.Find(typeof(SubscriberNameProbeMessage))!
            .Handlers.Should().ContainSingle().Subject;

        descriptor.SubscriberName.Should().BeNull();
        SubscriberNames.Resolve(descriptor).Should().Be(typeof(SubscriberNameProbeHandler).FullName);
    }

    /// <summary>
    ///     An event observed by the subscriber name probe handlers.
    /// </summary>
    private sealed record SubscriberNameProbeMessage;

    /// <summary>
    ///     A handler that takes its subscriber name from its registration.
    /// </summary>
    private sealed class SubscriberNameProbeHandler : IMessageHandler<SubscriberNameProbeMessage, string>
    {
        /// <inheritdoc />
        public string Handle(SubscriberNameProbeMessage message)
        {
            return "handled";
        }
    }

    /// <summary>
    ///     A handler that declares its subscriber name with the attribute.
    /// </summary>
    [SubscriberName("billing.probe")]
    private sealed class AttributedProbeHandler : IMessageHandler<SubscriberNameProbeMessage, string>
    {
        /// <inheritdoc />
        public string Handle(SubscriberNameProbeMessage message)
        {
            return "handled";
        }
    }
}
