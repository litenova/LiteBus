using System.Collections;
using LiteBus.Events;
using LiteBus.Events.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Abstractions;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Mediator.UnitTests.Projections;

[Collection("Sequential")]
public sealed class ProjectionModuleWiringTests : LiteBusTestBase
{
    [Fact]
    public void Build_WithStatelessAndStatefulProjections_ShouldRegisterHandlersInMessageRegistry()
    {
        var configuration = BuildConfiguration(target =>
        {
            target.UseInMemoryStorage();
            target.RegisterStateless<WiringShopProjection, WiringOrderLine, string, WiringOrderPlaced>("wiring.shop-lines");
            target.RegisterStateful<WiringOrderCounterProjection, WiringOrderCount, string, WiringOrderPlaced>("wiring.shop-count");
        });

        configuration.TryGetContext<IMessageRegistry>(out var messageRegistry).Should().BeTrue();

        var statelessHandler = typeof(StatelessProjectionHandler<WiringOrderLine, string, WiringOrderPlaced>);
        var statefulHandler = typeof(StatefulProjectionHandler<WiringOrderCount, string, WiringOrderPlaced>);

        var descriptor = messageRegistry!.Find(typeof(WiringOrderPlaced));
        descriptor.Should().NotBeNull();
        descriptor!.Handlers.Select(handler => handler.HandlerType).Should().Contain(statelessHandler);
        descriptor.Handlers.Select(handler => handler.HandlerType).Should().Contain(statefulHandler);

        configuration.Registry.Descriptors.Should().ContainSingle(candidate =>
            candidate.DependencyType == statelessHandler &&
            candidate.ImplementationType == statelessHandler &&
            candidate.Lifetime == InstanceLifetime.Scoped);
        configuration.Registry.Descriptors.Should().ContainSingle(candidate =>
            candidate.DependencyType == statefulHandler &&
            candidate.ImplementationType == statefulHandler &&
            candidate.Lifetime == InstanceLifetime.Scoped);
    }

    [Fact]
    public void Build_WithAttributedProjection_ShouldRecordSubscriberNameAndImmediateDispatch()
    {
        var configuration = BuildConfiguration(target =>
        {
            target.UseInMemoryStorage();
            target.RegisterStateless<WiringShopProjection, WiringOrderLine, string, WiringOrderPlaced>("wiring.shop-lines");
            target.RegisterStateful<WiringOrderCounterProjection, WiringOrderCount, string, WiringOrderPlaced>("wiring.shop-count");
        });

        var registry = ProjectionRegistryFrom(configuration);

        registry.Find("wiring.shop-lines").Should().NotBeNull();
        registry.Find("wiring.shop-lines")!.SubscriberName.Should().Be("wiring.shop-lines");
        registry.Find("wiring.shop-lines")!.DispatchImmediately.Should().BeTrue();

        registry.Find("wiring.shop-count").Should().NotBeNull();
        registry.Find("wiring.shop-count")!.SubscriberName.Should().Be("wiring.shop-count");
        registry.Find("wiring.shop-count")!.DispatchImmediately.Should().BeFalse();
    }

    [Fact]
    public void RegisterFromAssembly_WithMixedTypes_ShouldFindBothKindsAndSkipAbstractTypes()
    {
        var module = new ProjectionModule(configure =>
        {
            configure.UseInMemoryStorage();
            configure.RegisterFromAssembly(typeof(ProjectionModuleWiringTests).Assembly);
        });

        var configuration = new RecordingModuleConfiguration();
        var children = new List<IModule>();
        module.DeclareChildren(children.Add);

        foreach (var child in children)
        {
            child.Build(configuration);
        }

        module.Build(configuration);

        var registry = configuration.Registry.Descriptors
            .Select(descriptor => descriptor.Instance)
            .OfType<IProjectionRegistry>()
            .Distinct()
            .Should().ContainSingle().Subject;

        registry.Find("wiring.shop-lines").Should().NotBeNull();
        registry.Find("wiring.shop-lines")!.IsStateful.Should().BeFalse();

        registry.Find("WiringOrderCounterProjection").Should().NotBeNull();
        registry.Find("WiringOrderCounterProjection")!.IsStateful.Should().BeTrue();

        registry.List().Select(entry => entry.ProjectionType).Should().NotContain(typeof(WiringAbstractProjection));
        registry.List().Select(entry => entry.ProjectionType).Should().NotContain(typeof(WiringOpenProjection<>));
    }

    [Fact]
    public async Task PublishAsync_WithRegisteredProjections_ShouldApplyEachProjectionOnce()
    {
        var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddEvents(events => events.Register<WiringOrderPlaced>());
                registry.AddProjections(projections =>
                {
                    projections.UseInMemoryStorage();
                    projections.RegisterStateless<WiringShopProjection, WiringOrderLine, string, WiringOrderPlaced>("wiring.shop-lines");
                    projections.RegisterStateful<WiringOrderCounterProjection, WiringOrderCount, string, WiringOrderPlaced>("wiring.shop-count");
                });
            })
            .BuildServiceProvider();

        var mediator = provider.GetRequiredService<IEventMediator>();
        var envelopeId = Guid.NewGuid();
        var settings = EventSettingsWithEnvelope(envelopeId);

        await mediator.PublishAsync(new WiringOrderPlaced("order-1"), settings).ConfigureAwait(false);
        await mediator.PublishAsync(new WiringOrderPlaced("order-1"), settings).ConfigureAwait(false);

        var store = provider.GetRequiredService<InMemoryProjectionStore>();
        store.Snapshot<WiringOrderLine, string>().Should().ContainSingle();
        store.Load<WiringOrderLine, string>("order-1").Should().Be(new WiringOrderLine("order-1"));
        store.Load<WiringOrderCount, string>("order-1").Should().Be(new WiringOrderCount(1));

        var secondEnvelopeId = Guid.NewGuid();
        await mediator.PublishAsync(new WiringOrderPlaced("order-1"), EventSettingsWithEnvelope(secondEnvelopeId)).ConfigureAwait(false);

        store.Snapshot<WiringOrderLine, string>().Should().ContainSingle();
        store.Load<WiringOrderCount, string>("order-1").Should().Be(new WiringOrderCount(2));

        var projections = provider.GetRequiredService<IProjectionRegistry>();
        projections.Find("wiring.shop-lines")!.SubscriberName.Should().Be("wiring.shop-lines");
        projections.Find("wiring.shop-lines")!.DispatchImmediately.Should().BeTrue();
        projections.Find("wiring.shop-count")!.SubscriberName.Should().Be("wiring.shop-count");
    }

    [Fact]
    public void Build_WithRegisteredProjections_ShouldRegisterCompositionSection()
    {
        var configuration = BuildConfiguration(target =>
        {
            target.UseInMemoryStorage();
            target.RegisterStateless<WiringShopProjection, WiringOrderLine, string, WiringOrderPlaced>("wiring.shop-lines");
        });

        var registry = ProjectionRegistryFrom(configuration);
        var section = configuration.Registry.Descriptors.Should().ContainSingle(candidate =>
            candidate.DependencyType == typeof(ICompositionSectionSource)).Subject;

        section.Instance.Should().BeSameAs(registry);
        ((ICompositionSectionSource) section.Instance!).SectionName.Should().Be("projections");
    }

    [Fact]
    public void Build_WhenSameProjectionTypeRegisteredUnderTwoNames_ShouldThrow()
    {
        var act = () => BuildConfiguration(target =>
        {
            target.UseInMemoryStorage();
            target.RegisterStateless<WiringShopProjection, WiringOrderLine, string, WiringOrderPlaced>("wiring.one");
            target.RegisterStateless<WiringShopProjection, WiringOrderLine, string, WiringOrderPlaced>("wiring.two");
        });

        act.Should().Throw<LiteBusConfigurationException>().WithMessage("*multiple projection names*");
    }

    private static RecordingModuleConfiguration BuildConfiguration(Action<ProjectionModuleBuilder> configure)
    {
        var module = new ProjectionModule(configure);

        var children = new List<IModule>();
        module.DeclareChildren(children.Add);

        var configuration = new RecordingModuleConfiguration();
        foreach (var child in children)
        {
            child.Build(configuration);
        }

        module.Build(configuration);
        return configuration;
    }

    private static IProjectionRegistry ProjectionRegistryFrom(RecordingModuleConfiguration configuration)
    {
        // The registry instance is registered twice: once as IProjectionRegistry and once as the
        // projections composition section collection item.
        return configuration.Registry.Descriptors
            .Select(descriptor => descriptor.Instance)
            .OfType<IProjectionRegistry>()
            .Distinct()
            .Should().ContainSingle().Subject;
    }

    private static EventMediationSettings EventSettingsWithEnvelope(Guid envelopeId)
    {
        var cause = new MediationCause(envelopeId.ToString("D"), envelopeId.ToString("D"), MediationCauseSource.Outbox);
        var dispatch = new OutboxDispatchContext(
            envelopeId,
            "wiring.order-placed",
            1,
            cause,
            ExecutionIdentity.Anonymous,
            OutboxDispatchKind.Background);

        return new EventMediationSettings
        {
            Cause = cause,
            Items = new Dictionary<string, object> { [OutboxDispatchContext.MediationItemsKey] = dispatch },
        };
    }

    private sealed record WiringOrderPlaced(string OrderId) : IEvent;

    private sealed record WiringOrderLine(string OrderId);

    private sealed record WiringOrderCount(int Total);

    [SubscriberName("wiring.shop-lines")]
    [DispatchImmediately]
    private sealed class WiringShopProjection : IProjection<WiringOrderLine, string, WiringOrderPlaced>
    {
        public IReadOnlyList<ProjectionWrite<WiringOrderLine, string>> Project(WiringOrderPlaced message)
        {
            return [new ProjectionWrite<WiringOrderLine, string>.InsertIfAbsent(message.OrderId, new WiringOrderLine(message.OrderId))];
        }
    }

    private sealed class WiringOrderCounterProjection : IStatefulProjection<WiringOrderCount, string, WiringOrderPlaced>
    {
        public IReadOnlyList<string> KeysFor(WiringOrderPlaced message)
        {
            return [message.OrderId];
        }

        public WiringOrderCount? Apply(string key, WiringOrderCount? current, WiringOrderPlaced message)
        {
            return new WiringOrderCount((current?.Total ?? 0) + 1);
        }
    }

    private abstract class WiringAbstractProjection : IProjection<WiringOrderLine, string, WiringOrderPlaced>
    {
        public abstract IReadOnlyList<ProjectionWrite<WiringOrderLine, string>> Project(WiringOrderPlaced message);
    }

    private sealed class WiringOpenProjection<T> : IProjection<WiringOrderLine, string, WiringOrderPlaced>
    {
        public IReadOnlyList<ProjectionWrite<WiringOrderLine, string>> Project(WiringOrderPlaced message)
        {
            return [];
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
