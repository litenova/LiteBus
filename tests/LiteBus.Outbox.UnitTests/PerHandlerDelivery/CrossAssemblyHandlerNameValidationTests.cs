using System.Reflection;
using System.Reflection.Emit;
using LiteBus.Events;
using LiteBus.Events.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Storage.InMemory;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Outbox.UnitTests.PerHandlerDelivery;

/// <summary>
///     Verifies runtime cross-assembly duplicate simple handler name validation in <see cref="OutboxModule" />
///     and visibility in <see cref="LiteBusCompositionSummary" />.
/// </summary>
[Collection("Sequential")]
public sealed class CrossAssemblyHandlerNameValidationTests : LiteBusTestBase
{
    /// <summary>
    ///     Verifies that two internal handlers from distinct assemblies sharing a simple name for one event fail
    ///     per-handler outbox composition when neither declares a subscriber name.
    /// </summary>
    [Fact]
    public void EnablePerHandlerDelivery_CrossAssemblyInternalHandlersWithSameSimpleName_ShouldThrow()
    {
        var billingAssembly = BuildInternalHandlerAssembly(
            "Billing.Module.Dynamic",
            "Billing.Module.Handlers.OrderPlacedHandler",
            typeof(CrossAssemblyOrderPlaced));
        var shippingAssembly = BuildInternalHandlerAssembly(
            "Shipping.Module.Dynamic",
            "Shipping.Module.Handlers.OrderPlacedHandler",
            typeof(CrossAssemblyOrderPlaced));

        var act = () =>
        {
            _ = new ServiceCollection().AddLiteBus(registry =>
            {
                registry.AddMessaging(_ =>
                {
                });

                registry.AddEvents(builder =>
                {
                    builder.Register<CrossAssemblyOrderPlaced>();
                    builder.RegisterFromAssembly(billingAssembly);
                    builder.RegisterFromAssembly(shippingAssembly);
                });

                registry.AddOutbox(builder =>
                {
                    builder.UseInMemoryStorage();
                    builder.EnablePerHandlerDelivery();
                });
            });
        };

        act.Should()
            .Throw<LiteBusConfigurationException>()
            .WithMessage(
                "*CrossAssemblyOrderPlaced*" +
                "*OrderPlacedHandler*" +
                "*Billing.Module.Handlers.OrderPlacedHandler*Billing.Module.Dynamic*" +
                "*Shipping.Module.Handlers.OrderPlacedHandler*Shipping.Module.Dynamic*" +
                "*[SubscriberName(...)]*");
    }

    /// <summary>
    ///     Verifies that disambiguating a cross-assembly internal handler with <see cref="SubscriberNameAttribute" />
    ///     satisfies per-handler outbox validation.
    /// </summary>
    [Fact]
    public void EnablePerHandlerDelivery_CrossAssemblyInternalHandlersDisambiguatedBySubscriberName_ShouldSucceed()
    {
        var billingAssembly = BuildInternalHandlerAssembly(
            "Billing.Disambiguated.Dynamic",
            "Billing.Module.Handlers.OrderPlacedHandler",
            typeof(CrossAssemblyOrderPlaced),
            subscriberName: "billing.order-placed");
        var shippingAssembly = BuildInternalHandlerAssembly(
            "Shipping.Disambiguated.Dynamic",
            "Shipping.Module.Handlers.OrderPlacedHandler",
            typeof(CrossAssemblyOrderPlaced));

        var act = () =>
        {
            _ = new ServiceCollection().AddLiteBus(registry =>
            {
                registry.AddMessaging(_ =>
                {
                });

                registry.AddEvents(builder =>
                {
                    builder.Register<CrossAssemblyOrderPlaced>();
                    builder.RegisterFromAssembly(billingAssembly);
                    builder.RegisterFromAssembly(shippingAssembly);
                });

                registry.AddOutbox(builder =>
                {
                    builder.UseInMemoryStorage();
                    builder.EnablePerHandlerDelivery();
                });
            });
        };

        act.Should().NotThrow();
    }

    /// <summary>
    ///     Verifies that two internal handlers in different namespaces of the same assembly sharing a simple name
    ///     do not trigger the cross-assembly collision check.
    /// </summary>
    [Fact]
    public void EnablePerHandlerDelivery_SameAssemblyDifferentNamespaceHandlersWithSameSimpleName_ShouldSucceed()
    {
        var moduleAssembly = BuildTwoInternalHandlersInSameAssembly(
            "Single.Module.Dynamic",
            "Single.Module.Billing.OrderPlacedHandler",
            "Single.Module.Shipping.OrderPlacedHandler",
            typeof(CrossAssemblyOrderPlaced));

        var act = () =>
        {
            _ = new ServiceCollection().AddLiteBus(registry =>
            {
                registry.AddMessaging(_ =>
                {
                });

                registry.AddEvents(builder =>
                {
                    builder.Register<CrossAssemblyOrderPlaced>();
                    builder.RegisterFromAssembly(moduleAssembly);
                });

                registry.AddOutbox(builder =>
                {
                    builder.UseInMemoryStorage();
                    builder.EnablePerHandlerDelivery();
                });
            });
        };

        act.Should().NotThrow();
    }

    /// <summary>
    ///     Verifies that without per-handler delivery, cross-assembly simple-name collisions still appear in
    ///     <see cref="LiteBusCompositionSummary" />.
    /// </summary>
    [Fact]
    public void WithoutPerHandlerDelivery_CrossAssemblyInternalHandlersWithSameSimpleName_ShouldRecordInCompositionSummary()
    {
        var billingAssembly = BuildInternalHandlerAssembly(
            "Billing.Summary.Dynamic",
            "Billing.Module.Handlers.OrderPlacedHandler",
            typeof(CrossAssemblyOrderPlaced));
        var shippingAssembly = BuildInternalHandlerAssembly(
            "Shipping.Summary.Dynamic",
            "Shipping.Module.Handlers.OrderPlacedHandler",
            typeof(CrossAssemblyOrderPlaced));

        var provider = new ServiceCollection().AddLiteBus(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });

            registry.AddEvents(builder =>
            {
                builder.Register<CrossAssemblyOrderPlaced>();
                builder.RegisterFromAssembly(billingAssembly);
                builder.RegisterFromAssembly(shippingAssembly);
            });

            registry.AddOutbox(builder =>
            {
                builder.UseInMemoryStorage();
            });
        }).BuildServiceProvider();

        var summary = provider.GetRequiredService<LiteBusCompositionSummary>();

        summary.CrossAssemblyHandlerNameCollisions.Should().ContainSingle()
            .Which.Should().Contain("OrderPlacedHandler")
            .And.Contain("Billing.Module.Handlers.OrderPlacedHandler")
            .And.Contain("Shipping.Module.Handlers.OrderPlacedHandler");

        summary.ToString().Should().Contain("cross-assembly handler name collision:");
    }

    private static Assembly BuildInternalHandlerAssembly(
        string assemblyName,
        string fullTypeName,
        Type eventType,
        string? subscriberName = null)
    {
        var assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName(assemblyName),
            AssemblyBuilderAccess.Run);
        var moduleBuilder = assemblyBuilder.DefineDynamicModule($"{assemblyName}.dll");

        DefineInternalEventHandlerType(moduleBuilder, fullTypeName, eventType, subscriberName);

        return assemblyBuilder;
    }

    private static Assembly BuildTwoInternalHandlersInSameAssembly(
        string assemblyName,
        string firstFullTypeName,
        string secondFullTypeName,
        Type eventType)
    {
        var assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName(assemblyName),
            AssemblyBuilderAccess.Run);
        var moduleBuilder = assemblyBuilder.DefineDynamicModule($"{assemblyName}.dll");

        DefineInternalEventHandlerType(moduleBuilder, firstFullTypeName, eventType, subscriberName: null);
        DefineInternalEventHandlerType(moduleBuilder, secondFullTypeName, eventType, subscriberName: null);

        return assemblyBuilder;
    }

    private static Type DefineInternalEventHandlerType(
        ModuleBuilder moduleBuilder,
        string fullTypeName,
        Type eventType,
        string? subscriberName)
    {
        var handlerInterface = typeof(IEventHandler<>).MakeGenericType(eventType);

        var typeBuilder = moduleBuilder.DefineType(
            fullTypeName,
            TypeAttributes.NotPublic | TypeAttributes.Class | TypeAttributes.Sealed,
            typeof(object),
            [handlerInterface]);

        if (subscriberName is not null)
        {
            var attributeConstructor = typeof(SubscriberNameAttribute).GetConstructor([typeof(string)])!;
            typeBuilder.SetCustomAttribute(new CustomAttributeBuilder(attributeConstructor, [subscriberName]));
        }

        var handleAsync = typeBuilder.DefineMethod(
            nameof(IAsyncMessageHandler<object>.HandleAsync),
            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.HideBySig | MethodAttributes.NewSlot,
            typeof(Task),
            [eventType, typeof(CancellationToken)]);

        var il = handleAsync.GetILGenerator();
        il.Emit(OpCodes.Call, typeof(Task).GetProperty(nameof(Task.CompletedTask))!.GetGetMethod()!);
        il.Emit(OpCodes.Ret);

        var interfaceMethod = typeof(IAsyncMessageHandler<>).MakeGenericType(eventType)
            .GetMethod(nameof(IAsyncMessageHandler<object>.HandleAsync))!;
        typeBuilder.DefineMethodOverride(handleAsync, interfaceMethod);

        return typeBuilder.CreateType();
    }

    /// <summary>
    ///     A public event shared across the dynamically generated module assemblies.
    /// </summary>
    public sealed record CrossAssemblyOrderPlaced : IEvent;
}
