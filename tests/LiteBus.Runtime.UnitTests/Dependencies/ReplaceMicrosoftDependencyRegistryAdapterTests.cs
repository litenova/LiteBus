using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Runtime.Extensions.Microsoft.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Runtime.UnitTests;

public sealed class ReplaceMicrosoftDependencyRegistryAdapterTests
{
    [Fact]
    public void Replace_AfterRegister_ShouldResolveReplacement()
    {
        var services = new ServiceCollection();
        var adapter = new MicrosoftDependencyRegistryAdapter(services);

        adapter.Register(new DependencyDescriptor(typeof(ITestService), typeof(TestServiceA)));
        adapter.Replace(new DependencyDescriptor(typeof(ITestService), typeof(TestServiceB)));

        adapter.Count.Should().Be(1);
        services.Count(service => service.ServiceType == typeof(ITestService)).Should().Be(1);
        services.Should().ContainSingle(service => service.ServiceType == typeof(ITestService))
            .Which.ImplementationType.Should().Be<TestServiceB>();

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<ITestService>().Should().BeOfType<TestServiceB>();
    }

    [Fact]
    public void Register_WithConflictingBinding_ShouldThrowLiteBusConfigurationException()
    {
        var services = new ServiceCollection();
        var adapter = new MicrosoftDependencyRegistryAdapter(services);

        adapter.Register(new DependencyDescriptor(typeof(ITestService), typeof(TestServiceA)));

        var act = () => adapter.Register(new DependencyDescriptor(typeof(ITestService), typeof(TestServiceB)));

        act.Should().Throw<LiteBusConfigurationException>()
            .WithMessage("*ITestService*");
    }

    [Fact]
    public void Register_AfterReplaceWithConflictingBinding_ShouldThrowLiteBusConfigurationException()
    {
        var services = new ServiceCollection();
        var adapter = new MicrosoftDependencyRegistryAdapter(services);

        adapter.Register(new DependencyDescriptor(typeof(ITestService), typeof(TestServiceA)));
        adapter.Replace(new DependencyDescriptor(typeof(ITestService), typeof(TestServiceB)));

        var act = () => adapter.Register(new DependencyDescriptor(typeof(ITestService), typeof(TestServiceA)));

        act.Should().Throw<LiteBusConfigurationException>()
            .WithMessage("*ITestService*");
    }

    [Fact]
    public void Replace_AfterRegister_ShouldPreserveExternalDescriptorsWithSameServiceType()
    {
        var services = new ServiceCollection();
        var adapter = new MicrosoftDependencyRegistryAdapter(services);
        var externalBefore = new TestServiceA();
        var externalAfter = new TestServiceA();
        var firstReplacement = new TestServiceB();
        var secondReplacement = new TestServiceB();

        services.AddSingleton<ITestService>(externalBefore);
        adapter.Register(new DependencyDescriptor(typeof(ITestService), typeof(TestServiceB)));
        services.AddSingleton<ITestService>(externalAfter);

        adapter.Replace(new DependencyDescriptor(typeof(ITestService), firstReplacement));

        services.Count(service => service.ServiceType == typeof(ITestService)).Should().Be(3);
        services.Any(service => ReferenceEquals(service.ImplementationInstance, externalBefore)).Should().BeTrue();
        services.Any(service => ReferenceEquals(service.ImplementationInstance, externalAfter)).Should().BeTrue();
        services.Any(service => ReferenceEquals(service.ImplementationInstance, firstReplacement)).Should().BeTrue();
        services.Any(service => service.ImplementationType == typeof(TestServiceB)).Should().BeFalse();

        adapter.Replace(new DependencyDescriptor(typeof(ITestService), secondReplacement));

        services.Count(service => service.ServiceType == typeof(ITestService)).Should().Be(3);
        services.Any(service => ReferenceEquals(service.ImplementationInstance, externalBefore)).Should().BeTrue();
        services.Any(service => ReferenceEquals(service.ImplementationInstance, externalAfter)).Should().BeTrue();
        services.Any(service => ReferenceEquals(service.ImplementationInstance, secondReplacement)).Should().BeTrue();
        services.Any(service => ReferenceEquals(service.ImplementationInstance, firstReplacement)).Should().BeFalse();

        using var provider = services.BuildServiceProvider();
        provider.GetServices<ITestService>().Should().Equal(externalBefore, secondReplacement, externalAfter);
        provider.GetRequiredService<ITestService>().Should().BeSameAs(externalAfter);
    }

    [Fact]
    public void Replace_WithoutTrackedRegistration_ShouldReplacePreExistingSingleBinding()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ITestService, TestServiceA>();
        var adapter = new MicrosoftDependencyRegistryAdapter(services);

        adapter.Replace(new DependencyDescriptor(typeof(ITestService), typeof(TestServiceB)));

        adapter.Count.Should().Be(1);
        services.Count(service => service.ServiceType == typeof(ITestService)).Should().Be(1);
        services.Should().ContainSingle(service => service.ServiceType == typeof(ITestService))
            .Which.ImplementationType.Should().Be<TestServiceB>();

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<ITestService>().Should().BeOfType<TestServiceB>();
    }

    [Fact]
    public void Replace_WithoutTrackedRegistration_ShouldPreservePositionOfPreExistingBinding()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IGenericTestService<string>, GenericTestService<string>>();
        services.AddSingleton<ITestService, TestServiceA>();
        var adapter = new MicrosoftDependencyRegistryAdapter(services);

        adapter.Replace(new DependencyDescriptor(typeof(ITestService), typeof(TestServiceB)));

        services.Select(service => service.ServiceType).Should()
            .Equal(typeof(IGenericTestService<string>), typeof(ITestService));
    }

    [Fact]
    public void Register_DefaultPortAfterPreExistingServiceRegistration_ShouldPreserveExistingRegistration()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ITestService, TestServiceB>();
        var adapter = new MicrosoftDependencyRegistryAdapter(services);

        adapter.Register(DependencyDescriptor.ForDefaultPort(typeof(ITestService), typeof(TestServiceA)));

        services.Count(service => service.ServiceType == typeof(ITestService)).Should().Be(1);
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<ITestService>().Should().BeOfType<TestServiceB>();
    }
}
