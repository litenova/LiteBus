using LiteBus.Projections;
using LiteBus.Projections.Abstractions;

namespace LiteBus.Mediator.UnitTests.Projections;

/// <summary>
///     Verifies the projection registry reports its registrations as the projections composition section.
/// </summary>
public sealed class ProjectionRegistryCompositionSectionTests
{
    /// <summary>
    ///     Confirms an empty registry names the section and contributes no data.
    /// </summary>
    [Fact]
    public void GetData_WhenRegistryIsEmpty_ShouldReturnNull()
    {
        var registry = new ProjectionRegistry();

        registry.SectionName.Should().Be("projections");
        registry.GetData().Should().BeNull();
    }

    /// <summary>
    ///     Confirms registered projections appear in the section data with their types and flags.
    /// </summary>
    [Fact]
    public void GetData_WhenProjectionsAreRegistered_ShouldListEveryProjection()
    {
        var registry = new ProjectionRegistry()
            .Register(new ProjectionDescriptor(
                "customers",
                typeof(SectionCustomerRow),
                typeof(string),
                typeof(SectionCustomerChanged),
                typeof(SectionCustomerProjection),
                isStateful: false,
                "customers",
                dispatchImmediately: true,
                eventIdSelector: null))
            .Register(new ProjectionDescriptor(
                "orders",
                typeof(SectionCounterRow),
                typeof(string),
                typeof(SectionCustomerChanged),
                typeof(SectionOrderProjection),
                isStateful: true,
                "orders",
                dispatchImmediately: false,
                eventIdSelector: message => ((SectionCustomerChanged) message).Key));

        var data = registry.GetData().Should().BeOfType<SortedDictionary<string, object?>>().Subject;

        data.Keys.Should().ContainSingle().Which.Should().Be("projections");
        var projections = data["projections"].Should().BeAssignableTo<IReadOnlyList<SortedDictionary<string, object?>>>().Subject;
        projections.Should().HaveCount(2);

        var customers = projections.Single(entry => entry["name"] as string == "customers");
        customers["isStateful"].Should().Be(false);
        customers["dispatchImmediately"].Should().Be(true);
        customers["hasEventIdSelector"].Should().Be(false);
        customers["subscriberName"].Should().Be("customers");
        customers["projectionType"].Should().Be(typeof(SectionCustomerProjection).FullName);
        customers["readModelType"].Should().Be(typeof(SectionCustomerRow).FullName);
        customers["keyType"].Should().Be(typeof(string).FullName);
        customers["eventType"].Should().Be(typeof(SectionCustomerChanged).FullName);

        var orders = projections.Single(entry => entry["name"] as string == "orders");
        orders["isStateful"].Should().Be(true);
        orders["hasEventIdSelector"].Should().Be(true);
    }

    private sealed record SectionCustomerRow(string Name);

    private sealed record SectionCounterRow(int Count);

    private sealed record SectionCustomerChanged(string Key);

    private sealed class SectionCustomerProjection : IProjection<SectionCustomerRow, string, SectionCustomerChanged>
    {
        public IReadOnlyList<ProjectionWrite<SectionCustomerRow, string>> Project(SectionCustomerChanged message)
        {
            return [];
        }
    }

    private sealed class SectionOrderProjection : IStatefulProjection<SectionCounterRow, string, SectionCustomerChanged>
    {
        public IReadOnlyList<string> KeysFor(SectionCustomerChanged message)
        {
            return [message.Key];
        }

        public SectionCounterRow? Apply(string key, SectionCounterRow? current, SectionCustomerChanged message)
        {
            return current;
        }
    }
}
