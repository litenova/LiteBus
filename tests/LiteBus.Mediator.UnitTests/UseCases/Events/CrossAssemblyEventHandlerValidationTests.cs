using System.Reflection;
using System.Reflection.Emit;
using LiteBus.Events;
using LiteBus.Events.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Mediator.UnitTests.UseCases.Events;

/// <summary>
///     Verifies <see cref="EventModuleBuilder.RequireDistinctHandlerSimpleNames" /> and cross-assembly handler
///     collision reporting in <see cref="LiteBusCompositionSummary" />.
/// </summary>
[Collection("Sequential")]
public sealed class CrossAssemblyEventHandlerValidationTests : LiteBusTestBase
{
    /// <summary>
    ///     Verifies that enabling <see cref="EventModuleBuilder.RequireDistinctHandlerSimpleNames" /> fails
    ///     composition when two internal event handlers from distinct assemblies share the same simple name.
    /// </summary>
    [Fact]
    public void RequireDistinctHandlerSimpleNames_CrossAssemblyInternalHandlersWithSameSimpleName_ShouldThrow()
    {
        var warehouseAssembly = BuildInternalHandlerAssembly(
            "Warehouse.Module.Dynamic",
            "Warehouse.Module.Handlers.InventoryAdjustedHandler",
            typeof(InventoryAdjustedEvent));
        var catalogAssembly = BuildInternalHandlerAssembly(
            "Catalog.Module.Dynamic",
            "Catalog.Module.Handlers.InventoryAdjustedHandler",
            typeof(InventoryAdjustedEvent));

        var act = () =>
        {
            _ = new ServiceCollection().AddLiteBus(registry =>
            {
                registry.AddMessaging(_ =>
                {
                });

                registry.AddEvents(builder =>
                {
                    builder.RequireDistinctHandlerSimpleNames();
                    builder.Register<InventoryAdjustedEvent>();
                    builder.RegisterFromAssembly(warehouseAssembly);
                    builder.RegisterFromAssembly(catalogAssembly);
                });
            });
        };

        act.Should()
            .Throw<LiteBusConfigurationException>()
            .WithMessage(
                "*RequireDistinctHandlerSimpleNames*" +
                "*InventoryAdjustedEvent*" +
                "*InventoryAdjustedHandler*" +
                "*Catalog.Module.Handlers.InventoryAdjustedHandler*Catalog.Module.Dynamic*" +
                "*Warehouse.Module.Handlers.InventoryAdjustedHandler*Warehouse.Module.Dynamic*" +
                "*[SubscriberName(...)]*");
    }

    /// <summary>
    ///     Verifies that POCO events handled by <see cref="IEventHandler{TEvent}" /> across distinct assemblies
    ///     are also validated when <see cref="EventModuleBuilder.RequireDistinctHandlerSimpleNames" /> is enabled.
    /// </summary>
    [Fact]
    public void RequireDistinctHandlerSimpleNames_CrossAssemblyInternalHandlersForPocoEvent_ShouldThrow()
    {
        var warehouseAssembly = BuildInternalHandlerAssembly(
            "Warehouse.Poco.Dynamic",
            "Warehouse.Module.Handlers.PocoAdjustedHandler",
            typeof(PocoInventoryAdjustedEvent));
        var catalogAssembly = BuildInternalHandlerAssembly(
            "Catalog.Poco.Dynamic",
            "Catalog.Module.Handlers.PocoAdjustedHandler",
            typeof(PocoInventoryAdjustedEvent));

        var act = () =>
        {
            _ = new ServiceCollection().AddLiteBus(registry =>
            {
                registry.AddMessaging(_ =>
                {
                });

                registry.AddEvents(builder =>
                {
                    builder.RequireDistinctHandlerSimpleNames();
                    builder.RegisterFromAssembly(warehouseAssembly);
                    builder.RegisterFromAssembly(catalogAssembly);
                });
            });
        };

        act.Should()
            .Throw<LiteBusConfigurationException>()
            .WithMessage("*PocoInventoryAdjustedEvent*PocoAdjustedHandler*");
    }

    /// <summary>
    ///     Verifies that disambiguating a cross-assembly internal event handler with
    ///     <see cref="SubscriberNameAttribute" /> satisfies
    ///     <see cref="EventModuleBuilder.RequireDistinctHandlerSimpleNames" /> and clears the summary collision.
    /// </summary>
    [Fact]
    public void RequireDistinctHandlerSimpleNames_DisambiguatedWithSubscriberName_ShouldSucceedAndReportNoCollision()
    {
        var warehouseAssembly = BuildInternalHandlerAssembly(
            "Warehouse.Disambiguated.Dynamic",
            "Warehouse.Module.Handlers.InventoryAdjustedHandler",
            typeof(InventoryAdjustedEvent),
            subscriberName: "warehouse.inventory-adjusted");
        var catalogAssembly = BuildInternalHandlerAssembly(
            "Catalog.Disambiguated.Dynamic",
            "Catalog.Module.Handlers.InventoryAdjustedHandler",
            typeof(InventoryAdjustedEvent));

        var provider = new ServiceCollection().AddLiteBus(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });

            registry.AddEvents(builder =>
            {
                builder.RequireDistinctHandlerSimpleNames();
                builder.Register<InventoryAdjustedEvent>();
                builder.RegisterFromAssembly(warehouseAssembly);
                builder.RegisterFromAssembly(catalogAssembly);
            });
        }).BuildServiceProvider();

        provider.GetRequiredService<LiteBusCompositionSummary>()
            .CrossAssemblyHandlerNameCollisions.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies that two internal handlers in the same assembly under different namespaces do not fail
    ///     <see cref="EventModuleBuilder.RequireDistinctHandlerSimpleNames" />.
    /// </summary>
    [Fact]
    public void RequireDistinctHandlerSimpleNames_SameAssemblyDifferentNamespaces_ShouldSucceed()
    {
        var moduleAssembly = BuildTwoInternalHandlersInSameAssembly(
            "Inventory.SameAssembly.Dynamic",
            "Inventory.Module.Stock.InventoryAdjustedHandler",
            "Inventory.Module.Audit.InventoryAdjustedHandler",
            typeof(InventoryAdjustedEvent));

        var provider = new ServiceCollection().AddLiteBus(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });

            registry.AddEvents(builder =>
            {
                builder.RequireDistinctHandlerSimpleNames();
                builder.Register<InventoryAdjustedEvent>();
                builder.RegisterFromAssembly(moduleAssembly);
            });
        }).BuildServiceProvider();

        provider.GetRequiredService<LiteBusCompositionSummary>()
            .CrossAssemblyHandlerNameCollisions.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies that cross-assembly simple-name collisions are recorded in
    ///     <see cref="LiteBusCompositionSummary" /> even when
    ///     <see cref="EventModuleBuilder.RequireDistinctHandlerSimpleNames" /> is not enabled.
    /// </summary>
    [Fact]
    public void DefaultEventModule_CrossAssemblyInternalHandlersWithSameSimpleName_ShouldRecordInSummary()
    {
        var warehouseAssembly = BuildInternalHandlerAssembly(
            "Warehouse.Summary.Dynamic",
            "Warehouse.Module.Handlers.InventoryAdjustedHandler",
            typeof(InventoryAdjustedEvent));
        var catalogAssembly = BuildInternalHandlerAssembly(
            "Catalog.Summary.Dynamic",
            "Catalog.Module.Handlers.InventoryAdjustedHandler",
            typeof(InventoryAdjustedEvent));

        var provider = new ServiceCollection().AddLiteBus(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });

            registry.AddEvents(builder =>
            {
                builder.Register<InventoryAdjustedEvent>();
                builder.RegisterFromAssembly(warehouseAssembly);
                builder.RegisterFromAssembly(catalogAssembly);
            });
        }).BuildServiceProvider();

        var summary = provider.GetRequiredService<LiteBusCompositionSummary>();

        summary.CrossAssemblyHandlerNameCollisions.Should().ContainSingle()
            .Which.Should().Contain("InventoryAdjustedHandler")
            .And.Contain("Warehouse.Module.Handlers.InventoryAdjustedHandler")
            .And.Contain("Catalog.Module.Handlers.InventoryAdjustedHandler");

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
    ///     An <see cref="IEvent" /> shared across the dynamically generated module assemblies.
    /// </summary>
    public sealed record InventoryAdjustedEvent : IEvent;

    /// <summary>
    ///     A POCO event shared across the dynamically generated module assemblies.
    /// </summary>
    public sealed record PocoInventoryAdjustedEvent;
}
