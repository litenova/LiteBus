using System.Collections;
using LiteBus.Events.Abstractions;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;
using LiteBus.Projections.Storage.Marten;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Messaging.Abstractions;
using Marten;

namespace LiteBus.Storage.UnitTests.Projections.Marten;

public sealed class ProjectionModuleBuilderMartenExtensionsTests
{
    [Fact]
    public void UseMartenProjections_ShouldRegisterStorageModule()
    {
        var module = new ProjectionModule(builder => builder.UseMartenProjections());

        var children = new List<IModule>();
        module.DeclareChildren(children.Add);

        children.Should().ContainSingle().Which.Should().BeOfType<MartenProjectionStorageModule>();
    }

    [Fact]
    public void UseMartenProjections_WithSecondStorage_ShouldThrow()
    {
        var builder = new ProjectionModuleBuilder();
        builder.UseMartenProjections();

        var act = () => builder.UseInMemoryStorage();

        act.Should().Throw<DurableStorageConfigurationException>();
    }

    [Fact]
    public void UseInMemoryStorage_WithMartenSecond_ShouldThrow()
    {
        var builder = new ProjectionModuleBuilder();
        builder.UseInMemoryStorage();

        var act = () => builder.UseMartenProjections();

        act.Should().Throw<DurableStorageConfigurationException>();
    }

    [Fact]
    public void Build_WithMartenStorage_ShouldRegisterTransactionRunner()
    {
        var module = new ProjectionModule(builder => builder.UseMartenProjections());
        var configuration = new RecordingModuleConfiguration();

        var children = new List<IModule>();
        module.DeclareChildren(children.Add);
        foreach (var child in children)
        {
            child.Build(configuration);
        }

        module.Build(configuration);

        var descriptor = configuration.Registry.Descriptors.Should().ContainSingle(
            candidate => candidate.DependencyType == typeof(IProjectionTransactionRunner)).Subject;
        descriptor.Lifetime.Should().Be(InstanceLifetime.Singleton);
        descriptor.Factory.Should().NotBeNull();
    }

    [Fact]
    public void Build_WithMartenStorage_ShouldResolveRunnerFromServices()
    {
        var module = new ProjectionModule(builder => builder.UseMartenProjections());
        var configuration = new RecordingModuleConfiguration();

        var children = new List<IModule>();
        module.DeclareChildren(children.Add);
        foreach (var child in children)
        {
            child.Build(configuration);
        }

        module.Build(configuration);

        var descriptor = configuration.Registry.Descriptors.Single(
            candidate => candidate.DependencyType == typeof(IProjectionTransactionRunner));
        var services = new DictionaryServiceProvider(new Dictionary<Type, object?>
        {
            [typeof(IDocumentStore)] = FakeMartenSessionProxy.CreateStore(new FakeMartenProjectionDatabase()),
            [typeof(IMessageSerializer)] = new FakeProjectionMessageSerializer(),
            [typeof(ProjectionOptions)] = new ProjectionOptions(),
            [typeof(TimeProvider)] = TimeProvider.System,
        });

        var resolved = descriptor.Factory!.Invoke(services);

        resolved.Should().BeOfType<MartenProjectionTransactionRunner>();
    }

    private sealed class DictionaryServiceProvider : IServiceProvider
    {
        private readonly Dictionary<Type, object?> services;

        public DictionaryServiceProvider(Dictionary<Type, object?> services)
        {
            this.services = services;
        }

        public object? GetService(Type serviceType)
        {
            return this.services.TryGetValue(serviceType, out var service) ? service : null;
        }
    }

    private sealed class RecordingDependencyRegistry : IDependencyRegistry
    {
        private readonly List<DependencyDescriptor> descriptors = [];

        public IReadOnlyList<DependencyDescriptor> Descriptors => this.descriptors;

        public int Count => this.descriptors.Count;

        public void Register(DependencyDescriptor descriptor)
        {
            this.descriptors.Add(descriptor);
        }

        public void RegisterCollection(DependencyDescriptor descriptor)
        {
            this.descriptors.Add(descriptor);
        }

        public IEnumerator<DependencyDescriptor> GetEnumerator()
        {
            return this.descriptors.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return this.GetEnumerator();
        }
    }

    private sealed class RecordingModuleConfiguration : IModuleConfiguration
    {
        private readonly Dictionary<Type, object> contexts = new();

        public RecordingModuleConfiguration()
        {
            this.Registry = new RecordingDependencyRegistry();
        }

        public RecordingDependencyRegistry Registry { get; }

        public IDependencyRegistry DependencyRegistry => this.Registry;

        public IReadOnlyList<Type> StartupTasks => [];

        public IReadOnlyList<Type> BackgroundServices => [];

        public IReadOnlyList<DiagnosticCheckDescriptor> DiagnosticChecks => [];

        public IReadOnlyList<Action> CompositionValidations => [];

        public void RegisterStartupTask(Type implementationType)
        {
        }

        public void RegisterBackgroundService(Type implementationType)
        {
        }

        public void RegisterDiagnosticCheck(Type implementationType, string name)
        {
        }

        public void RegisterCompositionValidation(Action validate)
        {
        }

        public T GetContext<T>() where T : class
        {
            return (T) this.contexts[typeof(T)];
        }

        public void SetContext<T>(T context) where T : class
        {
            this.contexts[typeof(T)] = context;
        }

        public bool TryGetContext<T>(out T? context) where T : class
        {
            if (this.contexts.TryGetValue(typeof(T), out var value))
            {
                context = (T) value;
                return true;
            }

            context = null;
            return false;
        }

        public T GetOrCreateContext<T>(Func<T> factory) where T : class
        {
            if (this.contexts.TryGetValue(typeof(T), out var value))
            {
                return (T) value;
            }

            var created = factory();
            this.contexts[typeof(T)] = created;
            return created;
        }
    }
}
