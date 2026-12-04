using System.Reflection;
using System.Reflection.Emit;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.DomainEvents;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Outbox.UnitTests.DomainEvents;

/// <summary>
///     Verifies the outbox builder registers concrete domain event translators from an assembly scan, following the
///     same conflict rule as explicit translator calls.
/// </summary>
public sealed class TranslatorAssemblyScanTests
{
    /// <summary>
    ///     Verifies the scan registers concrete translators and skips abstract and open generic shapes.
    /// </summary>
    [Fact]
    public void RegisterTranslatorsFromAssembly_should_register_concrete_translators_and_skip_abstract_shapes()
    {
        var builder = new OutboxModuleBuilder();
        builder.RegisterTranslatorsFromAssembly(EmitScanAssembly("ScanTranslators", includeConflict: false));

        var decisions = builder.CollectDomainEventDecisions();

        decisions.TryGetTranslator(typeof(ScanOrderPlaced), out var registration).Should().BeTrue();
        registration!.TranslatorType!.Name.Should().Be("ScanOrderTranslator");
        decisions.TryGetTranslator(typeof(ScanOrderShipped), out _).Should().BeFalse();
    }

    /// <summary>
    ///     Verifies scanning the same assembly twice is a no-op and keeps the fluent builder.
    /// </summary>
    [Fact]
    public void RegisterTranslatorsFromAssembly_called_twice_should_be_a_noop()
    {
        var builder = new OutboxModuleBuilder();
        var assembly = EmitScanAssembly("RepeatedScanTranslators", includeConflict: false);

        builder.RegisterTranslatorsFromAssembly(assembly).Should().BeSameAs(builder);
        builder.RegisterTranslatorsFromAssembly(assembly).Should().BeSameAs(builder);

        builder.CollectDomainEventDecisions()
            .TryGetTranslator(typeof(ScanOrderPlaced), out _).Should().BeTrue();
    }

    /// <summary>
    ///     Verifies the scan fails composition naming both translators when the assembly holds two translators for
    ///     the same event.
    /// </summary>
    [Fact]
    public void RegisterTranslatorsFromAssembly_should_fail_for_conflicting_translators_naming_both()
    {
        var builder = new OutboxModuleBuilder();
        var assembly = EmitScanAssembly("ConflictingScanTranslators", includeConflict: true);

        var act = () => builder.RegisterTranslatorsFromAssembly(assembly);

        act.Should().Throw<LiteBusConfigurationException>()
            .WithMessage("*ScanOrderPlaced*ScanOrderTranslator*ConflictingScanTranslator*");
    }

    /// <summary>
    ///     Verifies the scan rejects a null assembly.
    /// </summary>
    [Fact]
    public void RegisterTranslatorsFromAssembly_should_reject_a_null_assembly()
    {
        var builder = new OutboxModuleBuilder();

        var act = () => builder.RegisterTranslatorsFromAssembly(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies the run-time translator factory rejects an open event type.
    /// </summary>
    [Fact]
    public void Translator_factory_should_reject_an_open_event_type()
    {
        var act = () => DomainEventTranslatorRegistration.ForTranslator(typeof(OpenScanEvent<>), typeof(ScanProbeTranslator));

        act.Should().Throw<ArgumentException>()
            .WithMessage("*closed event*");
    }

    /// <summary>
    ///     Verifies the run-time translator factory rejects a translator that translates another event.
    /// </summary>
    [Fact]
    public void Translator_factory_should_reject_a_translator_for_another_event()
    {
        var act = () => DomainEventTranslatorRegistration.ForTranslator(typeof(ScanOrderShipped), typeof(ScanProbeTranslator));

        act.Should().Throw<ArgumentException>()
            .WithMessage("*ScanProbeTranslator*ScanOrderShipped*");
    }

    /// <summary>
    ///     Verifies the run-time translator factory rejects an abstract translator type.
    /// </summary>
    [Fact]
    public void Translator_factory_should_reject_an_abstract_translator()
    {
        var act = () => DomainEventTranslatorRegistration.ForTranslator(typeof(ScanOrderPlaced), typeof(AbstractScanTranslator));

        act.Should().Throw<ArgumentException>()
            .WithMessage("*closed, constructible*");
    }

    /// <summary>
    ///     Verifies the run-time translator factory rejects null arguments.
    /// </summary>
    [Fact]
    public void Translator_factory_should_reject_null_arguments()
    {
        var actEvent = () => DomainEventTranslatorRegistration.ForTranslator(null!, typeof(ScanProbeTranslator));
        var actTranslator = () => DomainEventTranslatorRegistration.ForTranslator(typeof(ScanOrderPlaced), null!);

        actEvent.Should().Throw<ArgumentNullException>();
        actTranslator.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Emits an assembly holding one concrete translator, one abstract translator, and one open generic translator.
    /// </summary>
    /// <param name="assemblyName">The dynamic assembly name.</param>
    /// <param name="includeConflict">Whether to emit a second concrete translator for the same event.</param>
    /// <returns>The emitted assembly.</returns>
    private static Assembly EmitScanAssembly(string assemblyName, bool includeConflict)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(assemblyName), AssemblyBuilderAccess.Run);
        var module = assembly.DefineDynamicModule(assemblyName);

        EmitTranslator(module, "ScanOrderTranslator", typeof(ScanOrderPlaced));
        EmitAbstractTranslator(module, "AbstractScanTranslator", typeof(ScanOrderShipped));
        EmitOpenTranslator(module, "OpenScanTranslator");

        if (includeConflict)
        {
            EmitTranslator(module, "ConflictingScanTranslator", typeof(ScanOrderPlaced));
        }

        return assembly;
    }

    /// <summary>
    ///     Emits a concrete translator for one event type.
    /// </summary>
    /// <param name="module">The dynamic module receiving the translator.</param>
    /// <param name="typeName">The translator type name.</param>
    /// <param name="eventType">The closed event type the translator handles.</param>
    /// <returns>The emitted translator type.</returns>
    private static Type EmitTranslator(ModuleBuilder module, string typeName, Type eventType)
    {
        var translatorContract = typeof(IDomainEventTranslator<>).MakeGenericType(eventType);
        var builder = module.DefineType(typeName, TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed);
        builder.AddInterfaceImplementation(translatorContract);
        builder.DefineDefaultConstructor(MethodAttributes.Public);

        var method = builder.DefineMethod(
            nameof(IDomainEventTranslator<ScanOrderPlaced>.TranslateAsync),
            MethodAttributes.Public | MethodAttributes.Virtual,
            typeof(ValueTask<IReadOnlyList<object>>),
            [eventType, typeof(DomainEventTranslationContext), typeof(CancellationToken)]);

        var body = method.GetILGenerator();
        var result = body.DeclareLocal(typeof(ValueTask<IReadOnlyList<object>>));
        body.Emit(OpCodes.Ldloca_S, result);
        body.Emit(OpCodes.Initobj, typeof(ValueTask<IReadOnlyList<object>>));
        body.Emit(OpCodes.Ldloc_S, result);
        body.Emit(OpCodes.Ret);

        builder.DefineMethodOverride(method, translatorContract.GetMethod(nameof(IDomainEventTranslator<ScanOrderPlaced>.TranslateAsync))!);

        return builder.CreateType()!;
    }

    /// <summary>
    ///     Emits an abstract translator the scan must skip.
    /// </summary>
    /// <param name="module">The dynamic module receiving the translator.</param>
    /// <param name="typeName">The translator type name.</param>
    /// <param name="eventType">The closed event type the translator handles.</param>
    /// <returns>The emitted translator type.</returns>
    private static Type EmitAbstractTranslator(ModuleBuilder module, string typeName, Type eventType)
    {
        var builder = module.DefineType(typeName, TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Class);
        builder.AddInterfaceImplementation(typeof(IDomainEventTranslator<>).MakeGenericType(eventType));

        return builder.CreateType()!;
    }

    /// <summary>
    ///     Emits an open generic translator the scan must skip.
    /// </summary>
    /// <param name="module">The dynamic module receiving the translator.</param>
    /// <param name="typeName">The translator type name.</param>
    /// <returns>The emitted translator type.</returns>
    private static Type EmitOpenTranslator(ModuleBuilder module, string typeName)
    {
        var builder = module.DefineType(typeName, TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Class);
        var typeParameters = builder.DefineGenericParameters("TEvent");
        builder.AddInterfaceImplementation(typeof(IDomainEventTranslator<>).MakeGenericType(typeParameters[0]));

        return builder.CreateType()!;
    }

    /// <summary>
    ///     A domain event translated by the scanned translators.
    /// </summary>
    /// <remarks>
    ///     Public because the emitted scan assembly implements a translator over it, which a private event type
    ///     would make inaccessible across the assembly boundary.
    /// </remarks>
    public sealed record ScanOrderPlaced
    {
        /// <summary>
        ///     Gets the order identifier.
        /// </summary>
        public Guid OrderId { get; init; }
    }

    /// <summary>
    ///     A domain event translated only by shapes the scan must skip.
    /// </summary>
    /// <remarks>
    ///     Public because the emitted scan assembly references it, which a private event type would make
    ///     inaccessible across the assembly boundary.
    /// </remarks>
    public sealed record ScanOrderShipped
    {
        /// <summary>
        ///     Gets the order identifier.
        /// </summary>
        public Guid OrderId { get; init; }
    }

    /// <summary>
    ///     An open generic domain event shape the translator factory must reject.
    /// </summary>
    /// <typeparam name="TId">The identifier type closing the event.</typeparam>
    private sealed record OpenScanEvent<TId>
    {
        /// <summary>
        ///     Gets the order identifier.
        /// </summary>
        public TId OrderId { get; init; } = default!;
    }

    /// <summary>
    ///     A translator used to prove the run-time factory checks its arguments.
    /// </summary>
    private sealed class ScanProbeTranslator : IDomainEventTranslator<ScanOrderPlaced>
    {
        /// <inheritdoc />
        public ValueTask<IReadOnlyList<object>> TranslateAsync(
            ScanOrderPlaced domainEvent,
            DomainEventTranslationContext context,
            CancellationToken cancellationToken)
        {
            return new ValueTask<IReadOnlyList<object>>([]);
        }
    }

    /// <summary>
    ///     An abstract translator the run-time factory must reject.
    /// </summary>
    private abstract class AbstractScanTranslator : IDomainEventTranslator<ScanOrderPlaced>
    {
        /// <inheritdoc />
        public abstract ValueTask<IReadOnlyList<object>> TranslateAsync(
            ScanOrderPlaced domainEvent,
            DomainEventTranslationContext context,
            CancellationToken cancellationToken);
    }
}
