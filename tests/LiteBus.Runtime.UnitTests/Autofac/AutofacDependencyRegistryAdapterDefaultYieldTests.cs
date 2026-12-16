using System.Collections.Generic;
using Autofac;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Extensions.Autofac;

namespace LiteBus.Runtime.UnitTests;

/// <summary>
///     Covers a LiteBus default registration yielding to a registration the application made directly on the
///     Autofac container builder, matching the Microsoft DI adapter.
/// </summary>
public sealed class AutofacDependencyRegistryAdapterDefaultYieldTests
{
    /// <summary>
    ///     Confirms a LiteBus default registered after an application registration resolves to the application registration.
    /// </summary>
    [Fact]
    public void RegisterLiteBusDefault_AfterApplicationRegistration_ShouldYieldToApplicationRegistration()
    {
        var builder = new ContainerBuilder();
        builder.RegisterType<TestServiceB>().As<ITestService>();

        var adapter = new AutofacDependencyRegistryAdapter(builder);
        adapter.Register(new DependencyDescriptor(typeof(ITestService), typeof(TestServiceA)).AsLiteBusDefault());

        using var container = builder.Build();

        container.Resolve<ITestService>().Should().BeOfType<TestServiceB>();
        container.Resolve<IEnumerable<ITestService>>().Should().ContainSingle()
            .Which.Should().BeOfType<TestServiceB>();
    }

    /// <summary>
    ///     Confirms a LiteBus default instance registered after an application registration yields to it.
    /// </summary>
    [Fact]
    public void RegisterLiteBusDefaultInstance_AfterApplicationRegistration_ShouldYieldToApplicationRegistration()
    {
        var builder = new ContainerBuilder();
        builder.RegisterType<TestServiceB>().As<ITestService>();

        var adapter = new AutofacDependencyRegistryAdapter(builder);
        adapter.Register(new DependencyDescriptor(typeof(ITestService), new TestServiceA()).AsLiteBusDefault());

        using var container = builder.Build();

        container.Resolve<ITestService>().Should().BeOfType<TestServiceB>();
    }

    /// <summary>
    ///     Confirms a LiteBus default resolves when the application registered nothing itself.
    /// </summary>
    [Fact]
    public void RegisterLiteBusDefault_WithoutApplicationRegistration_ShouldResolveDefault()
    {
        var builder = new ContainerBuilder();
        var adapter = new AutofacDependencyRegistryAdapter(builder);

        adapter.Register(new DependencyDescriptor(typeof(ITestService), typeof(TestServiceA)).AsLiteBusDefault());

        using var container = builder.Build();

        container.Resolve<ITestService>().Should().BeOfType<TestServiceA>();
        container.Resolve<IEnumerable<ITestService>>().Should().ContainSingle();
    }

    /// <summary>
    ///     Confirms an application registration made after the LiteBus default still wins by resolving last.
    /// </summary>
    [Fact]
    public void RegisterLiteBusDefault_BeforeApplicationRegistration_ShouldResolveApplicationRegistration()
    {
        var builder = new ContainerBuilder();
        var adapter = new AutofacDependencyRegistryAdapter(builder);

        adapter.Register(new DependencyDescriptor(typeof(ITestService), typeof(TestServiceA)).AsLiteBusDefault());
        builder.RegisterType<TestServiceB>().As<ITestService>();

        using var container = builder.Build();

        container.Resolve<ITestService>().Should().BeOfType<TestServiceB>();
    }

    /// <summary>
    ///     Confirms an explicit registration after an application registration still resolves last, so the yield
    ///     applies only to LiteBus defaults.
    /// </summary>
    [Fact]
    public void RegisterExplicit_AfterApplicationRegistration_ShouldResolveExplicitRegistration()
    {
        var builder = new ContainerBuilder();
        builder.RegisterType<TestServiceB>().As<ITestService>();

        var adapter = new AutofacDependencyRegistryAdapter(builder);
        adapter.Register(new DependencyDescriptor(typeof(ITestService), typeof(TestServiceA)));

        using var container = builder.Build();

        container.Resolve<ITestService>().Should().BeOfType<TestServiceA>();
    }

    /// <summary>
    ///     Confirms a replacement resolves even when it carries the LiteBus default mark, because Replace is a
    ///     deliberate override that never yields.
    /// </summary>
    [Fact]
    public void ReplaceWithLiteBusDefault_AfterApplicationRegistration_ShouldResolveReplacement()
    {
        var builder = new ContainerBuilder();
        builder.RegisterType<TestServiceB>().As<ITestService>();

        var adapter = new AutofacDependencyRegistryAdapter(builder);
        adapter.Register(new DependencyDescriptor(typeof(ITestService), typeof(TestServiceA)));

        var replacement = new TestServiceC();
        adapter.Replace(new DependencyDescriptor(typeof(ITestService), replacement).AsLiteBusDefault());

        using var container = builder.Build();

        container.Resolve<ITestService>().Should().BeSameAs(replacement);
    }

    private sealed class TestServiceC : ITestService;
}
