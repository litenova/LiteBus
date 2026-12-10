using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Registry;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Runtime.Abstractions.Exceptions;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Mediator.UnitTests;

/// <summary>
///     Verifies exception-level refusal registration and delegate exception translation.
/// </summary>
[Collection("Sequential")]
public sealed class RefusalMappingTests
{
    /// <summary>
    ///     The owner recorded for mappings registered by the assembly scan under test.
    /// </summary>
    private const string TestOwner = "Tests";

    /// <summary>
    ///     Verifies the scan registers each attributed exception with its code, kind, title, retryable flag and
    ///     owner, and registers nothing for unattributed exceptions.
    /// </summary>
    [Fact]
    public void AddFromAssembly_when_attributed_exceptions_exist_should_register_each_with_owner()
    {
        var catalog = RefusalCatalog.CreateDefault();
        catalog.AddFromAssembly(typeof(RefusalMappingTests).Assembly, TestOwner);

        catalog.TryResolve("shop.order-limit", out var limited).Should().BeTrue();
        limited!.Kind.Should().Be(RefusalKind.Invalid);
        limited.Title.Should().Be("Order limit exceeded");
        limited.Retryable.Should().BeFalse();
        limited.Owner.Should().Be(TestOwner);

        catalog.TryResolve("shop.payment-conflict", out var conflicted).Should().BeTrue();
        conflicted!.Kind.Should().Be(RefusalKind.Conflict);
        conflicted.Title.Should().Be("Payment conflict");
        conflicted.Retryable.Should().BeTrue();
        conflicted.Owner.Should().Be(TestOwner);

        catalog.Entries.Where(entry => entry.Pattern.StartsWith("shop.", StringComparison.Ordinal)).Should().HaveCount(2);
        catalog.TryResolve("shop.unmapped", out _).Should().BeFalse();
    }

    /// <summary>
    ///     Verifies scanning the same assembly twice keeps the first mappings without throwing.
    /// </summary>
    [Fact]
    public void AddFromAssembly_when_called_twice_with_same_mappings_should_keep_first_without_throwing()
    {
        var catalog = RefusalCatalog.CreateDefault();

        var act = () =>
        {
            catalog.AddFromAssembly(typeof(RefusalMappingTests).Assembly, TestOwner);
            catalog.AddFromAssembly(typeof(RefusalMappingTests).Assembly, TestOwner);
        };

        act.Should().NotThrow();
        catalog.TryResolve("shop.order-limit", out var limited).Should().BeTrue();
        limited!.Owner.Should().Be(TestOwner);
    }

    /// <summary>
    ///     Verifies a scanned mapping that disagrees with an existing mapping fails composition.
    /// </summary>
    [Fact]
    public void AddFromAssembly_when_catalog_carries_conflicting_mapping_should_throw()
    {
        var catalog = RefusalCatalog.CreateDefault();
        catalog.Map("shop.order-limit", RefusalKind.Denied, "Different title", false, "Other");

        var act = () => catalog.AddFromAssembly(typeof(RefusalMappingTests).Assembly, TestOwner);

        act.Should().Throw<LiteBusConfigurationException>().WithMessage("*shop.order-limit*");
    }

    /// <summary>
    ///     Verifies an attribute naming an unknown refusal kind fails composition.
    /// </summary>
    [Fact]
    public void AddFromAssembly_when_kind_name_is_unknown_should_throw()
    {
        var catalog = RefusalCatalog.CreateDefault();
        var assembly = EmitAttributedAssembly(
            "UnknownKindCases",
            typeof(Exception),
            "shop.bogus",
            "Bogus",
            "Bogus failure",
            false);

        var act = () => catalog.AddFromAssembly(assembly, TestOwner);

        act.Should().Throw<LiteBusConfigurationException>().WithMessage("*Bogus*");
    }

    /// <summary>
    ///     Verifies an attribute on a type that is not an exception fails composition.
    /// </summary>
    [Fact]
    public void AddFromAssembly_when_attributed_type_is_not_an_exception_should_throw()
    {
        var catalog = RefusalCatalog.CreateDefault();
        var assembly = EmitAttributedAssembly(
            "NonExceptionCases",
            typeof(object),
            "shop.bogus",
            nameof(RefusalKind.Invalid),
            "Bogus failure",
            false);

        var act = () => catalog.AddFromAssembly(assembly, TestOwner);

        act.Should().Throw<LiteBusConfigurationException>();
    }

    /// <summary>
    ///     Verifies the delegate translator maps a matching exception and receives the refusal reader.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task UseRefusalExceptionTranslator_when_exception_matches_should_map_and_pass_reader()
    {
        var catalog = RefusalCatalog.CreateDefault();
        var builder = new MessageModuleBuilder(new MessageRegistry(), new MessageContractBuilder(), catalog);
        IRefusalReader? seen = null;
        builder.UseRefusalExceptionTranslator<OrderLimitExceededException>(
            (exception, refusals) =>
            {
                seen = refusals;
                return Refusal.Denied($"Order blocked at {exception.Limit}", "shop.order-limit");
            });

        var translator = CollectTranslators(builder).Should().ContainSingle().Subject;
        var refusal = await translator
            .TranslateAsync(new OrderLimitExceededException(5), CancellationToken.None)
            .ConfigureAwait(false);

        refusal.Should().NotBeNull();
        refusal!.Value.Outcome.Should().Be(MediationOutcome.Denied);
        refusal!.Value.Reason.Should().Be("Order blocked at 5");
        refusal!.Value.Code.Should().Be("shop.order-limit");
        seen.Should().BeSameAs(catalog);
    }

    /// <summary>
    ///     Verifies the delegate translator leaves an exception it does not recognize for the next translator.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task UseRefusalExceptionTranslator_when_exception_does_not_match_should_leave_it()
    {
        var builder = new MessageModuleBuilder(
            new MessageRegistry(),
            new MessageContractBuilder(),
            RefusalCatalog.CreateDefault());
        builder.UseRefusalExceptionTranslator<OrderLimitExceededException>(
            (exception, refusals) => Refusal.Denied($"Order blocked at {exception.Limit}", "shop.order-limit"));

        var translator = CollectTranslators(builder).Should().ContainSingle().Subject;
        var refusal = await translator
            .TranslateAsync(new InvalidOperationException("other failure"), CancellationToken.None)
            .ConfigureAwait(false);

        refusal.HasValue.Should().BeFalse();
    }

    /// <summary>
    ///     Verifies a null delegate is rejected.
    /// </summary>
    [Fact]
    public void UseRefusalExceptionTranslator_when_translate_is_null_should_throw()
    {
        var builder = new MessageModuleBuilder(
            new MessageRegistry(),
            new MessageContractBuilder(),
            RefusalCatalog.CreateDefault());

        var act = () => builder.UseRefusalExceptionTranslator<OrderLimitExceededException>(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies that throwing an exception an assembly scan registered with the Invalid kind ends the
    ///     mediation as that invalid refusal, not as a fault.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task An_attributed_invalid_exception_ends_mediation_as_the_declared_refusal()
    {
        var provider = BuildAttributionProvider();
        var command = new OrderLimitCommand { Failure = "limit" };

        var result = await provider.GetRequiredService<ICommandMediator>()
            .TrySendAsync(command).ConfigureAwait(false);

        result.Outcome.Should().Be(MediationOutcome.Invalid);
        result.Code.Should().Be("shop.order-limit");
        result.Reason.Should().Be("The order exceeds its limit.");

        var act = async () => await provider.GetRequiredService<ICommandMediator>()
            .SendAsync(command).ConfigureAwait(false);

        var thrown = await act.Should().ThrowAsync<LiteBusMessageInvalidException>().ConfigureAwait(false);
        thrown.Which.Failures.Should().ContainSingle(failure => failure.Code == "shop.order-limit");
    }

    /// <summary>
    ///     Verifies that throwing an exception an assembly scan registered with a kind other than Invalid ends
    ///     the mediation as a denial carrying the declared code, not as a fault.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task An_attributed_conflict_exception_ends_mediation_as_a_denial()
    {
        var provider = BuildAttributionProvider();
        var command = new OrderLimitCommand { Failure = "payment" };

        var result = await provider.GetRequiredService<ICommandMediator>()
            .TrySendAsync(command).ConfigureAwait(false);

        result.Outcome.Should().Be(MediationOutcome.Denied);
        result.Code.Should().Be("shop.payment-conflict");
        result.Reason.Should().Be("The payment conflicts with another attempt.");

        var act = async () => await provider.GetRequiredService<ICommandMediator>()
            .SendAsync(command).ConfigureAwait(false);

        var thrown = await act.Should().ThrowAsync<LiteBusMessageDeniedException>().ConfigureAwait(false);
        thrown.Which.Code.Should().Be("shop.payment-conflict");
    }

    /// <summary>
    ///     Builds a provider whose messaging composition registers the attributed exceptions in this assembly and
    ///     whose handler throws the one the command selects.
    /// </summary>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildAttributionProvider()
    {
        return new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(messaging => messaging.Refusals.AddFromAssembly(
                    typeof(RefusalMappingTests).Assembly,
                    TestOwner));

                registry.AddCommands(builder =>
                {
                    builder.Register<OrderLimitCommand>();
                    builder.Register<OrderLimitCommandHandler>();
                });
            })
            .BuildServiceProvider();
    }

    /// <summary>
    ///     Collects the refusal exception translators a builder registered through its build steps.
    /// </summary>
    /// <param name="builder">The builder holding the translator registrations.</param>
    /// <returns>The registered translators, in registration order.</returns>
    private static IReadOnlyList<IRefusalExceptionTranslator> CollectTranslators(MessageModuleBuilder builder)
    {
        var configuration = new RecordingModuleConfiguration();

        foreach (var step in builder.BuildSteps)
        {
            step(configuration);
        }

        return configuration.Registry.Descriptors
            .Select(descriptor => descriptor.Instance)
            .OfType<IRefusalExceptionTranslator>()
            .ToList();
    }

    /// <summary>
    ///     Emits an assembly holding one attributed type for scan failure cases.
    /// </summary>
    /// <param name="name">The assembly and stub type name.</param>
    /// <param name="baseType">The stub base type: an exception type, or <see cref="object" /> for misuse.</param>
    /// <param name="code">The refusal code the attribute carries.</param>
    /// <param name="kind">The refusal kind name the attribute carries.</param>
    /// <param name="title">The short title the attribute carries.</param>
    /// <param name="retryable">Whether the attribute marks the refusal retryable.</param>
    /// <returns>An assembly with one stub type carrying one refusal mapping.</returns>
    private static Assembly EmitAttributedAssembly(
        string name,
        Type baseType,
        string code,
        string kind,
        string title,
        bool retryable)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(name), AssemblyBuilderAccess.Run);
        var module = assembly.DefineDynamicModule(name);
        var stub = module.DefineType(
            name + ".Stub",
            TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class,
            baseType);
        var constructor = typeof(RefusalMappingAttribute).GetConstructor(
            [typeof(string), typeof(string), typeof(string), typeof(bool)])
            ?? throw new InvalidOperationException("The refusal mapping attribute constructor is missing.");
        stub.SetCustomAttribute(new CustomAttributeBuilder(constructor, [code, kind, title, retryable]));
        _ = stub.CreateType();

        return assembly;
    }

    [RefusalMapping("shop.order-limit", nameof(RefusalKind.Invalid), "Order limit exceeded")]
    private sealed class OrderLimitExceededException : Exception
    {
        public OrderLimitExceededException()
            : this(0)
        {
        }

        public OrderLimitExceededException(int limit)
            : base("The order exceeds its limit.")
        {
            Limit = limit;
        }

        public int Limit { get; }
    }

    [RefusalMapping("shop.payment-conflict", nameof(RefusalKind.Conflict), "Payment conflict", true)]
    private sealed class PaymentConflictException : Exception
    {
        public PaymentConflictException()
            : base("The payment conflicts with another attempt.")
        {
        }
    }

    private sealed class UnmappedException : Exception
    {
        public UnmappedException()
            : base("A failure with no refusal mapping.")
        {
        }
    }

    private sealed class RecordingModuleConfiguration : IModuleConfiguration
    {
        public RecordingDependencyRegistry Registry { get; } = new();

        public IDependencyRegistry DependencyRegistry => Registry;

        public IReadOnlyList<Type> StartupTasks => [];

        public IReadOnlyList<Type> BackgroundServices => [];

        public IReadOnlyList<DiagnosticCheckDescriptor> DiagnosticChecks => [];

        public void RegisterStartupTask(Type implementationType)
        {
            throw new NotSupportedException();
        }

        public void RegisterBackgroundService(Type implementationType)
        {
            throw new NotSupportedException();
        }

        public void RegisterDiagnosticCheck(Type implementationType, string name)
        {
            throw new NotSupportedException();
        }

        public IReadOnlyList<Action> CompositionValidations => [];

        public void RegisterCompositionValidation(Action validate)
        {
        }

        public T GetContext<T>()
            where T : class
        {
            throw new NotSupportedException();
        }

        public void SetContext<T>(T context)
            where T : class
        {
            throw new NotSupportedException();
        }

        public bool TryGetContext<T>(out T? context)
            where T : class
        {
            context = null;

            return false;
        }

        public T GetOrCreateContext<T>(Func<T> factory)
            where T : class
        {
            throw new NotSupportedException();
        }
    }

    private sealed class RecordingDependencyRegistry : IDependencyRegistry
    {
        private readonly List<DependencyDescriptor> _descriptors = [];

        public IReadOnlyList<DependencyDescriptor> Descriptors => _descriptors;

        public int Count => _descriptors.Count;

        public void Register(DependencyDescriptor descriptor)
        {
            ArgumentNullException.ThrowIfNull(descriptor);
            _descriptors.Add(descriptor);
        }

        public void RegisterCollection(DependencyDescriptor descriptor)
        {
            ArgumentNullException.ThrowIfNull(descriptor);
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

    private sealed class OrderLimitCommand : ICommand<string>
    {
        public string? Failure { get; set; }
    }

    private sealed class OrderLimitCommandHandler : ICommandHandler<OrderLimitCommand, string>
    {
        public Task<string> HandleAsync(OrderLimitCommand message, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(message);

            if (message.Failure == "payment")
            {
                throw new PaymentConflictException();
            }

            throw new OrderLimitExceededException(5);
        }
    }
}
