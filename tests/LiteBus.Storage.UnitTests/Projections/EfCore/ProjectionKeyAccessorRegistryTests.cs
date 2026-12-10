using LiteBus.Projections.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.UnitTests;

/// <summary>
///     Verifies the projection key accessor registry resolves, rejects conflicts, and replaces deliberately.
/// </summary>
public sealed class ProjectionKeyAccessorRegistryTests
{
    /// <summary>
    ///     Confirms registering the same accessor instance twice keeps the first registration.
    /// </summary>
    [Fact]
    public void Register_WhenSameInstanceRepeats_ShouldResolve()
    {
        var registry = new ProjectionKeyAccessorRegistry();
        var accessor = new FixedOrderKeyAccessor();
        using var dbContext = CreateDbContext();

        registry.Register<OrderKey>(accessor);
        registry.Register<OrderKey>(accessor);

        object?[] expected = ["order-1", 1];
        registry.ToKeyValues<OrderRow, OrderKey>(dbContext, new OrderKey("order-1", 1)).Should().BeEquivalentTo(expected);
    }

    /// <summary>
    ///     Confirms registering a second instance of the same accessor type keeps the first registration.
    /// </summary>
    [Fact]
    public void Register_WhenSameAccessorTypeRepeats_ShouldResolve()
    {
        var registry = new ProjectionKeyAccessorRegistry();
        using var dbContext = CreateDbContext();

        registry.Register<OrderKey>(new FixedOrderKeyAccessor());
        registry.Register<OrderKey>(new FixedOrderKeyAccessor());

        object?[] expected = ["order-1", 1];
        registry.ToKeyValues<OrderRow, OrderKey>(dbContext, new OrderKey("order-1", 1)).Should().BeEquivalentTo(expected);
    }

    /// <summary>
    ///     Confirms concurrent registration and resolution never observe a partially updated registry.
    /// </summary>
    [Fact]
    public void RegisterAndResolve_WhenConcurrent_ShouldNotThrow()
    {
        var registry = new ProjectionKeyAccessorRegistry();
        var failures = new System.Collections.Concurrent.ConcurrentBag<Exception>();

        Parallel.For(
            0,
            64,
            iteration =>
            {
                try
                {
                    registry.Register<OrderKey>(new FixedOrderKeyAccessor());
                    registry.Register<string>(new StringKeyAccessor());
                    registry.Register<Guid>(new GuidKeyAccessor());

                    using var dbContext = CreateDbContext();
                    registry.ToKeyValues<OrderRow, OrderKey>(dbContext, new OrderKey("order-1", iteration));
                    registry.ToKeyValues<OrderRow, string>(dbContext, "order-1");
                    registry.ToKeyValues<OrderRow, Guid>(dbContext, Guid.Empty);
                }
                catch (Exception exception)
                {
                    failures.Add(exception);
                }
            });

        failures.Should().BeEmpty();
    }

    /// <summary>
    ///     Confirms registering a different accessor for the same key type fails and names the key type.
    /// </summary>
    [Fact]
    public void Register_WhenDifferentInstanceConflicts_ShouldThrow()
    {
        var registry = new ProjectionKeyAccessorRegistry().Register<OrderKey>(new FixedOrderKeyAccessor());

        var act = () => registry.Register<OrderKey>(new ReversedOrderKeyAccessor());

        act.Should().Throw<InvalidOperationException>().WithMessage("*OrderKey*");
    }

    /// <summary>
    ///     Confirms a deliberate replacement overrides the previous registration.
    /// </summary>
    [Fact]
    public void Replace_WhenOverrideRegistered_ShouldResolveNew()
    {
        var registry = new ProjectionKeyAccessorRegistry().Register<OrderKey>(new FixedOrderKeyAccessor());
        using var dbContext = CreateDbContext();

        registry.Replace<OrderKey>(new ReversedOrderKeyAccessor());

        object?[] expected = [1, "order-1"];
        registry.ToKeyValues<OrderRow, OrderKey>(dbContext, new OrderKey("order-1", 1)).Should().BeEquivalentTo(expected);
    }

    /// <summary>
    ///     Confirms registering no accessor fails before touching the registry.
    /// </summary>
    [Fact]
    public void Register_WhenAccessorIsNull_ShouldThrow()
    {
        var registry = new ProjectionKeyAccessorRegistry();

        var act = () => registry.Register<OrderKey>(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    private static DbContext CreateDbContext()
    {
        return new DbContext(new DbContextOptionsBuilder().UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options);
    }

    private sealed class OrderRow
    {
        public string OrderId { get; set; } = string.Empty;

        public int LineNumber { get; set; }
    }

    private sealed record OrderKey(string OrderId, int LineNumber);

    private sealed class FixedOrderKeyAccessor : IProjectionKeyAccessor<OrderKey>
    {
        public object?[] ToKeyValues(OrderKey key)
        {
            return [key.OrderId, key.LineNumber];
        }
    }

    private sealed class ReversedOrderKeyAccessor : IProjectionKeyAccessor<OrderKey>
    {
        public object?[] ToKeyValues(OrderKey key)
        {
            return [key.LineNumber, key.OrderId];
        }
    }

    private sealed class StringKeyAccessor : IProjectionKeyAccessor<string>
    {
        public object?[] ToKeyValues(string key)
        {
            return [key];
        }
    }

    private sealed class GuidKeyAccessor : IProjectionKeyAccessor<Guid>
    {
        public object?[] ToKeyValues(Guid key)
        {
            return [key];
        }
    }
}
