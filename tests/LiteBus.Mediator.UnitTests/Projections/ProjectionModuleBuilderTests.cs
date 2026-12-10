using System.Collections;
using LiteBus.Events.Abstractions;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Mediator.UnitTests.Projections;

public sealed class ProjectionModuleBuilderTests
{
    [Fact]
    public void RegisterStateless_WithValidCall_ShouldRecordDescriptor()
    {
        var configuration = BuildConfiguration(target =>
        {
            target.UseInMemoryStorage();
            target.RegisterStateless<BuilderCustomerProjection, CustomerRow, string, CustomerRenamed>("customers");
        });

        var registry = configuration.Registry.Descriptors
            .Select(descriptor => descriptor.Instance)
            .OfType<IProjectionRegistry>()
            .Distinct()
            .Should().ContainSingle().Subject;

        registry.Find("customers").Should().Be(new ProjectionDescriptor(
            "customers",
            typeof(CustomerRow),
            typeof(string),
            typeof(CustomerRenamed),
            typeof(BuilderCustomerProjection),
            isStateful: false,
            "customers",
            dispatchImmediately: false,
            eventIdSelector: null));
    }

    [Fact]
    public void RegisterStateful_WithValidCall_ShouldRecordStatefulDescriptor()
    {
        var configuration = BuildConfiguration(target =>
        {
            target.UseInMemoryStorage();
            target.RegisterStateful<BuilderOrderCountProjection, CounterRow, string, OrderPlaced>("orders");
        });

        var registry = configuration.Registry.Descriptors
            .Select(descriptor => descriptor.Instance)
            .OfType<IProjectionRegistry>()
            .Distinct()
            .Should().ContainSingle().Subject;

        registry.Find("orders")!.IsStateful.Should().BeTrue();
    }

    [Fact]
    public void RegisterStorage_WithSecondModule_ShouldThrow()
    {
        var builder = new ProjectionModuleBuilder();
        builder.UseInMemoryStorage();

        var act = () => builder.RegisterStorage(new InMemoryProjectionStorageModule());

        act.Should().Throw<DurableStorageConfigurationException>();
    }

    [Fact]
    public void DeclareChildren_WithoutStorage_ShouldThrow()
    {
        var module = new ProjectionModule(_ => { });

        var act = () => module.DeclareChildren(_ => { });

        act.Should().Throw<DurableStorageConfigurationException>();
    }

    [Fact]
    public void Build_WithoutDeclareChildren_ShouldThrow()
    {
        var module = new ProjectionModule(_ => { });

        var act = () => module.Build(new RecordingModuleConfiguration());

        act.Should().Throw<LiteBusConfigurationException>();
    }

    [Fact]
    public void ConfigureOptions_WithNegativeRetries_ShouldThrow()
    {
        var builder = new ProjectionModuleBuilder();

        var act = () => builder.ConfigureOptions(options => options with { MaxConcurrencyRetries = -1 });

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void RegisterStateless_WithConflictingName_ShouldThrow()
    {
        var builder = new ProjectionModuleBuilder();
        builder.UseInMemoryStorage();
        builder.RegisterStateless<BuilderCustomerProjection, CustomerRow, string, CustomerRenamed>("customers");

        var act = () => builder.RegisterStateless<OtherCustomerProjection, OtherCustomerRow, string, CustomerRenamed>("customers");

        act.Should().Throw<LiteBusConfigurationException>();
    }

    [Fact]
    public void Build_WithInMemoryStorage_ShouldRegisterRunnerAndStore()
    {
        var configuration = BuildConfiguration(target => target.UseInMemoryStorage());

        configuration.Registry.Descriptors.Should().ContainSingle(descriptor =>
            descriptor.DependencyType == typeof(IProjectionTransactionRunner));
        configuration.Registry.Descriptors.Should().ContainSingle(descriptor =>
            descriptor.DependencyType == typeof(InMemoryProjectionStore));
        configuration.Registry.Descriptors.Should().ContainSingle(descriptor =>
            descriptor.DependencyType == typeof(ProjectionOptions));
    }

    private static RecordingModuleConfiguration BuildConfiguration(Action<ProjectionModuleBuilder> configure)
    {
        var module = new ProjectionModule(configure);

        var children = new List<IModule>();
        module.DeclareChildren(children.Add);
        children.Should().ContainSingle().Which.Should().BeOfType<InMemoryProjectionStorageModule>();

        var configuration = new RecordingModuleConfiguration();
        foreach (var child in children)
        {
            child.Build(configuration);
        }

        module.Build(configuration);
        return configuration;
    }

    private sealed record CustomerRow(string Name, long SourceVersion) : IVersionedReadModel;

    private sealed record OtherCustomerRow(string Name, long SourceVersion) : IVersionedReadModel;

    private sealed record CounterRow(int Count);

    private sealed record CustomerRenamed(string CustomerId, string Name, long Version) : IEvent;

    private sealed record OrderPlaced(string OrderId, int Quantity) : IEvent;

    private sealed class BuilderCustomerProjection : IProjection<CustomerRow, string, CustomerRenamed>
    {
        public IReadOnlyList<ProjectionWrite<CustomerRow, string>> Project(CustomerRenamed message)
        {
            return [new ProjectionWrite<CustomerRow, string>.Upsert(message.CustomerId, new CustomerRow(message.Name, message.Version))];
        }
    }

    private sealed class OtherCustomerProjection : IProjection<OtherCustomerRow, string, CustomerRenamed>
    {
        public IReadOnlyList<ProjectionWrite<OtherCustomerRow, string>> Project(CustomerRenamed message)
        {
            return [new ProjectionWrite<OtherCustomerRow, string>.Upsert(message.CustomerId, new OtherCustomerRow(message.Name, message.Version))];
        }
    }

    private sealed class BuilderOrderCountProjection : IStatefulProjection<CounterRow, string, OrderPlaced>
    {
        public IReadOnlyList<string> KeysFor(OrderPlaced message)
        {
            return [message.OrderId];
        }

        public CounterRow? Apply(string key, CounterRow? current, OrderPlaced message)
        {
            return new CounterRow((current?.Count ?? 0) + message.Quantity);
        }
    }

    private sealed class RecordingDependencyRegistry : IDependencyRegistry
    {
        private readonly List<DependencyDescriptor> _descriptors = [];

        public IReadOnlyList<DependencyDescriptor> Descriptors => _descriptors;

        public int Count => _descriptors.Count;

        public void Register(DependencyDescriptor descriptor)
        {
            _descriptors.Add(descriptor);
        }

        public void RegisterCollection(DependencyDescriptor descriptor)
        {
            _descriptors.Add(descriptor);
        }

        public IEnumerator<DependencyDescriptor> GetEnumerator()
        {
            return _descriptors.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

    private sealed class RecordingModuleConfiguration : IModuleConfiguration
    {
        private readonly Dictionary<Type, object> _contexts = new();

        public RecordingModuleConfiguration()
        {
            Registry = new RecordingDependencyRegistry();
        }

        public RecordingDependencyRegistry Registry { get; }

        public IDependencyRegistry DependencyRegistry => Registry;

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
            return (T) _contexts[typeof(T)];
        }

        public void SetContext<T>(T context) where T : class
        {
            _contexts[typeof(T)] = context;
        }

        public bool TryGetContext<T>(out T? context) where T : class
        {
            if (_contexts.TryGetValue(typeof(T), out var value))
            {
                context = (T) value;
                return true;
            }

            context = null;
            return false;
        }

        public T GetOrCreateContext<T>(Func<T> factory) where T : class
        {
            if (_contexts.TryGetValue(typeof(T), out var value))
            {
                return (T) value;
            }

            var created = factory();
            _contexts[typeof(T)] = created;
            return created;
        }
    }
}
