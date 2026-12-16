using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Saga;

namespace LiteBus.Outbox.UnitTests.Saga;

/// <summary>
///     Verifies that the saga state type registry follows the single conflict rule: an identical repeat is a
///     no-op and a conflicting repeat fails composition naming both values.
/// </summary>
public sealed class SagaStateTypeRegistryConflictTests
{
    /// <summary>
    ///     Verifies that registering the same state type for one saga definition twice keeps the registration.
    /// </summary>
    [Fact]
    public void RegisterStateType_WhenRepeatedIdentically_ShouldBeNoOp()
    {
        var registry = new SagaStateTypeRegistry();

        registry.RegisterStateType<RegistryTestState>("registry-saga");
        registry.RegisterStateType<RegistryTestState>("registry-saga");

        registry.ResolveStateType("registry-saga").Should().Be<RegistryTestState>();
    }

    /// <summary>
    ///     Verifies that registering a different state type for one saga definition throws and names both types.
    /// </summary>
    [Fact]
    public void RegisterStateType_WhenRepeatedConflictingly_ShouldThrowNamingBothTypes()
    {
        var registry = new SagaStateTypeRegistry();
        registry.RegisterStateType<RegistryTestState>("registry-saga");

        var act = () => registry.RegisterStateType<OtherRegistryTestState>("registry-saga");

        act.Should().Throw<DurableStorageConfigurationException>()
            .Which.Message.Should().Contain(typeof(RegistryTestState).FullName);
        act.Should().Throw<DurableStorageConfigurationException>()
            .Which.Message.Should().Contain(typeof(OtherRegistryTestState).FullName);
        registry.ResolveStateType("registry-saga").Should().Be<RegistryTestState>();
    }

    /// <summary>
    ///     Verifies that mapping one contract to the same saga definition twice keeps the mapping.
    /// </summary>
    [Fact]
    public void MapContract_WhenRepeatedIdentically_ShouldBeNoOp()
    {
        var registry = new SagaStateTypeRegistry();

        registry.MapContract("tests.registry-event", "registry-saga");
        registry.MapContract("tests.registry-event", "registry-saga");

        registry.ResolveDefinitionId("tests.registry-event").Should().Be("registry-saga");
    }

    /// <summary>
    ///     Verifies that mapping one contract to a different saga definition throws and names both definitions.
    /// </summary>
    [Fact]
    public void MapContract_WhenRepeatedConflictingly_ShouldThrowNamingBothDefinitions()
    {
        var registry = new SagaStateTypeRegistry();
        registry.MapContract("tests.registry-event", "registry-saga");

        var act = () => registry.MapContract("tests.registry-event", "other-saga");

        act.Should().Throw<DurableStorageConfigurationException>()
            .Which.Message.Should().Contain("registry-saga");
        act.Should().Throw<DurableStorageConfigurationException>()
            .Which.Message.Should().Contain("other-saga");
        registry.ResolveDefinitionId("tests.registry-event").Should().Be("registry-saga");
    }

    /// <summary>
    ///     First saga state type registered by the registry conflict tests.
    /// </summary>
    private sealed class RegistryTestState
    {
    }

    /// <summary>
    ///     Second saga state type registered by the registry conflict tests.
    /// </summary>
    private sealed class OtherRegistryTestState
    {
    }
}
