using System.Collections;
using System.Diagnostics.CodeAnalysis;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Holds;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.PostgreSql;
using LiteBus.Storage.PostgreSql.Holds;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LiteBus.Storage.UnitTests.Holds;

/// <summary>
///     Covers the <c>UsePostgreSqlHolds</c> registration: the scoped provider factory, replacement of the
///     LiteBus default hold port, the explicit-provider conflict, and repeated registration.
/// </summary>
public sealed class PostgreSqlHoldsRegistrationTests
{
    [Fact]
    public void Build_WhenNoProviderRegistered_RegistersScopedPostgreSqlHoldProviderFactory()
    {
        var configuration = new FakeModuleConfiguration();

        new PostgreSqlHoldsModule().Build(configuration);

        var descriptor = configuration.Registry.Descriptors.Should().ContainSingle().Subject;
        descriptor.DependencyType.Should().Be<IHoldProvider>();
        descriptor.Lifetime.Should().Be(InstanceLifetime.Scoped);
        descriptor.IsLiteBusDefault.Should().BeFalse();
        descriptor.Factory.Should().NotBeNull();
    }

    [Fact]
    public void BuildFactory_WhenTransactionProviderRegistered_ResolvesPostgreSqlHoldProviderWithThatProvider()
    {
        var configuration = new FakeModuleConfiguration();
        var transactionProvider = new InactivePostgreSqlTransactionProvider();

        new PostgreSqlHoldsModule().Build(configuration);

        var descriptor = configuration.Registry.Descriptors.Should().ContainSingle().Subject;
        var provider = descriptor.Factory!(new FakeServiceProvider(transactionProvider));

        provider.Should().BeOfType<PostgreSqlHoldProvider>();
    }

    [Fact]
    public void BuildFactory_WhenTransactionProviderMissing_ResolvesPostgreSqlHoldProviderWithoutOne()
    {
        var configuration = new FakeModuleConfiguration();

        new PostgreSqlHoldsModule().Build(configuration);

        var descriptor = configuration.Registry.Descriptors.Should().ContainSingle().Subject;
        var provider = descriptor.Factory!(new FakeServiceProvider(null));

        provider.Should().BeOfType<PostgreSqlHoldProvider>();
    }

    [Fact]
    public void Build_WhenDefaultHoldProviderRegistered_ReplacesIt()
    {
        var configuration = new FakeModuleConfiguration();
        configuration.Registry.Register(DependencyDescriptor.ForDefaultPort(
            typeof(IHoldProvider),
            typeof(InProcessHoldProvider),
            InstanceLifetime.Singleton));

        new PostgreSqlHoldsModule().Build(configuration);

        var descriptor = configuration.Registry.Descriptors.Should().ContainSingle().Subject;
        descriptor.DependencyType.Should().Be<IHoldProvider>();
        descriptor.Factory.Should().NotBeNull();
        descriptor.IsLiteBusDefault.Should().BeFalse();
    }

    [Fact]
    public void Build_WhenExplicitHoldProviderRegistered_ThrowsConfigurationException()
    {
        var configuration = new FakeModuleConfiguration();
        configuration.Registry.Register(new DependencyDescriptor(
            typeof(IHoldProvider),
            new StubHoldProvider()));

        var build = () => new PostgreSqlHoldsModule().Build(configuration);

        build.Should().Throw<LiteBusConfigurationException>().WithMessage("*UsePostgreSqlHolds*");
    }

    [Fact]
    public void Build_WhenConfigurationNull_Throws()
    {
        var build = () => new PostgreSqlHoldsModule().Build(null!);

        build.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void UsePostgreSqlHolds_WhenCalledTwiceOnRegistry_RegistersModuleOnce()
    {
        var registry = new FakeModuleRegistry();

        registry.UsePostgreSqlHolds();
        var returned = registry.UsePostgreSqlHolds();

        returned.Should().BeSameAs(registry);
        registry.Modules.Should().ContainSingle().Subject.Should().BeOfType<PostgreSqlHoldsModule>();
    }

    [Fact]
    public void UsePostgreSqlHolds_WhenCalledOnBuilderTwice_RegistersModuleOnceAndReturnsBuilder()
    {
        var registry = new FakeModuleRegistry();
        var builder = new FakeLiteBusBuilder(registry);

        var returned = builder.UsePostgreSqlHolds().UsePostgreSqlHolds();

        returned.Should().BeSameAs(builder);
        registry.Modules.Should().ContainSingle().Subject.Should().BeOfType<PostgreSqlHoldsModule>();
    }

    [Fact]
    public void UsePostgreSqlHolds_WhenBuilderNull_Throws()
    {
        var act = () => ((ILiteBusBuilder) null!).UsePostgreSqlHolds();

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void UsePostgreSqlHolds_WhenRegistryNull_Throws()
    {
        var act = () => ((IModuleRegistry) null!).UsePostgreSqlHolds();

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void AddLiteBus_WithHoldsBeforeMessaging_ResolvesScopedPostgreSqlHoldProvider()
    {
        using var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.UsePostgreSqlHolds();
                registry.AddMessaging(messaging => messaging.UseHolds());
            })
            .BuildServiceProvider();

        using var firstScope = provider.CreateScope();
        var first = firstScope.ServiceProvider.GetRequiredService<IHoldProvider>();
        var againInScope = firstScope.ServiceProvider.GetRequiredService<IHoldProvider>();

        first.Should().BeOfType<PostgreSqlHoldProvider>();
        againInScope.Should().BeSameAs(first);

        using var secondScope = provider.CreateScope();
        secondScope.ServiceProvider.GetRequiredService<IHoldProvider>().Should().NotBeSameAs(first);
    }

    [Fact]
    public void AddLiteBus_WithMessagingBeforeHolds_ResolvesPostgreSqlHoldProviderOverTheDefault()
    {
        using var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(messaging => messaging.UseHolds());
                registry.UsePostgreSqlHolds();
            })
            .BuildServiceProvider();

        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<IHoldProvider>().Should().BeOfType<PostgreSqlHoldProvider>();
    }

    private sealed class StubHoldProvider : IHoldProvider
    {
        public Task<IAsyncDisposable> AcquireAsync(HoldAcquireRequest request, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class InactivePostgreSqlTransactionProvider : IPostgreSqlTransactionProvider
    {
        public bool TryGetCurrent(
            [NotNullWhen(true)] out NpgsqlConnection? connection,
            [NotNullWhen(true)] out NpgsqlTransaction? transaction)
        {
            connection = null;
            transaction = null;
            return false;
        }
    }

    private sealed class FakeServiceProvider : IServiceProvider
    {
        private readonly IPostgreSqlTransactionProvider? _transactionProvider;

        public FakeServiceProvider(IPostgreSqlTransactionProvider? transactionProvider)
        {
            _transactionProvider = transactionProvider;
        }

        public object? GetService(Type serviceType)
        {
            return serviceType == typeof(IPostgreSqlTransactionProvider) ? _transactionProvider : null;
        }
    }

    private sealed class FakeLiteBusBuilder : ILiteBusBuilder
    {
        public FakeLiteBusBuilder(IModuleRegistry modules)
        {
            Modules = modules;
        }

        public IModuleRegistry Modules { get; }
    }

    private sealed class FakeModuleRegistry : IModuleRegistry
    {
        public List<IModule> Modules { get; } = [];

        public IModuleRegistry Register(IModule module)
        {
            Modules.Add(module);
            return this;
        }

        public bool IsModuleRegistered<T>()
            where T : IModule
        {
            return Modules.Any(module => module.GetType() == typeof(T));
        }

        public T? Find<T>()
            where T : class, IModule
        {
            return Modules.OfType<T>().FirstOrDefault();
        }

        public IReadOnlyList<ModuleDescriptor> BuildOrder()
        {
            return [];
        }
    }

    private sealed class FakeModuleConfiguration : IModuleConfiguration
    {
        private readonly List<Type> _startupTasks = [];
        private readonly List<Type> _backgroundServices = [];
        private readonly List<DiagnosticCheckDescriptor> _diagnosticChecks = [];
        private readonly List<Action> _compositionValidations = [];
        private readonly Dictionary<Type, object> _contexts = [];

        public FakeDependencyRegistry Registry { get; } = new();

        public IDependencyRegistry DependencyRegistry => Registry;

        public IReadOnlyList<Type> StartupTasks => _startupTasks;

        public IReadOnlyList<Type> BackgroundServices => _backgroundServices;

        public IReadOnlyList<DiagnosticCheckDescriptor> DiagnosticChecks => _diagnosticChecks;

        public IReadOnlyList<Action> CompositionValidations => _compositionValidations;

        public void RegisterStartupTask(Type implementationType)
        {
            _startupTasks.Add(implementationType);
        }

        public void RegisterBackgroundService(Type implementationType)
        {
            _backgroundServices.Add(implementationType);
        }

        public void RegisterDiagnosticCheck(Type implementationType, string name)
        {
            _diagnosticChecks.Add(new DiagnosticCheckDescriptor(implementationType, name));
        }

        public void RegisterCompositionValidation(Action validate)
        {
            _compositionValidations.Add(validate);
        }

        public T GetContext<T>()
            where T : class
        {
            return (T) _contexts[typeof(T)];
        }

        public void SetContext<T>(T context)
            where T : class
        {
            _contexts[typeof(T)] = context;
        }

        public bool TryGetContext<T>(out T? context)
            where T : class
        {
            if (_contexts.TryGetValue(typeof(T), out var stored))
            {
                context = (T) stored;
                return true;
            }

            context = null;
            return false;
        }

        public T GetOrCreateContext<T>(Func<T> factory)
            where T : class
        {
            if (_contexts.TryGetValue(typeof(T), out var stored))
            {
                return (T) stored;
            }

            var created = factory();
            _contexts[typeof(T)] = created;
            return created;
        }
    }

    private sealed class FakeDependencyRegistry : IDependencyRegistry
    {
        public List<DependencyDescriptor> Descriptors { get; } = [];

        public int Count => Descriptors.Count;

        public void Register(DependencyDescriptor descriptor)
        {
            Descriptors.Add(descriptor);
        }

        public void Replace(DependencyDescriptor descriptor)
        {
            Descriptors.RemoveAll(existing =>
                existing.DependencyType == descriptor.DependencyType && !existing.IsCollectionRegistration);
            Descriptors.Add(descriptor);
        }

        public void RegisterCollection(DependencyDescriptor descriptor)
        {
            Descriptors.Add(descriptor);
        }

        public IEnumerator<DependencyDescriptor> GetEnumerator()
        {
            return Descriptors.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }
}
