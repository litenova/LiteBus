using LiteBus.Messaging;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Saga;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Extensions.OpenTelemetry;
using LiteBus.Testing;

namespace LiteBus.Extensions.UnitTests.Saga;

/// <summary>
///     Verifies the saga stuck-instances probe reports held and running instances that outwait their age.
/// </summary>
public sealed class SagaStuckInstancesDiagnosticCheckTests
{
    /// <summary>
    ///     The base timestamp used for deterministic saga row ages.
    /// </summary>
    private static readonly DateTimeOffset BaseTime = new(2026, 7, 17, 8, 0, 0, TimeSpan.Zero);

    /// <summary>
    ///     Verifies fresh held and running instances report healthy with empty stuck counts.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task CheckAsync_WhenInstancesAreFresh_ShouldReportHealthy()
    {
        var clock = new ManualTimeProvider(BaseTime);
        var store = CreateStore(clock);
        await SaveHeldAsync(store, "workspace-1").ConfigureAwait(false);

        clock.Advance(TimeSpan.FromMinutes(50));
        await SaveRunningAsync(store, "workspace-2").ConfigureAwait(false);

        clock.Advance(TimeSpan.FromMinutes(10));
        var result = await CreateCheck(store, clock).CheckAsync().ConfigureAwait(false);

        result.Status.Should().Be(DiagnosticStatus.Healthy);
        result.Data!["stuckHeld"].Should().Be(0);
        result.Data["stuckRunning"].Should().Be(0);
    }

    /// <summary>
    ///     Verifies a held instance older than the held age reports degraded with its identity.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task CheckAsync_WhenHeldInstanceExceedsAge_ShouldReportDegraded()
    {
        var clock = new ManualTimeProvider(BaseTime);
        var store = CreateStore(clock);
        await SaveHeldAsync(store, "workspace-1").ConfigureAwait(false);

        clock.Advance(TimeSpan.FromHours(2));
        var check = CreateCheck(store, clock);

        check.Name.Should().Be("saga.stuck");
        var result = await check.CheckAsync().ConfigureAwait(false);

        result.Status.Should().Be(DiagnosticStatus.Degraded);
        result.Data!["stuckHeld"].Should().Be(1);
        result.Data["stuckRunning"].Should().Be(0);
        ((string[]) result.Data["heldInstances"]!).Should().BeEquivalentTo(["erasure/workspace-1"]);
    }

    /// <summary>
    ///     Verifies a running instance older than the running age reports degraded.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task CheckAsync_WhenRunningInstanceExceedsAge_ShouldReportDegraded()
    {
        var clock = new ManualTimeProvider(BaseTime);
        var store = CreateStore(clock);
        await SaveRunningAsync(store, "workspace-2").ConfigureAwait(false);

        clock.Advance(TimeSpan.FromHours(25));
        var result = await CreateCheck(store, clock).CheckAsync().ConfigureAwait(false);

        result.Status.Should().Be(DiagnosticStatus.Degraded);
        result.Data!["stuckHeld"].Should().Be(0);
        result.Data["stuckRunning"].Should().Be(1);
        ((string[]) result.Data["runningInstances"]!).Should().BeEquivalentTo(["erasure/workspace-2"]);
    }

    /// <summary>
    ///     Verifies an instance exactly at the configured age is not reported, since only longer waits count.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task CheckAsync_WhenInstanceAgeEqualsConfiguredAge_ShouldReportHealthy()
    {
        var clock = new ManualTimeProvider(BaseTime);
        var store = CreateStore(clock);
        await SaveHeldAsync(store, "workspace-1").ConfigureAwait(false);

        clock.Advance(TimeSpan.FromHours(1));
        var result = await CreateCheck(store, clock).CheckAsync().ConfigureAwait(false);

        result.Status.Should().Be(DiagnosticStatus.Healthy);
        result.Data!["stuckHeld"].Should().Be(0);
    }

    /// <summary>
    ///     Verifies old completed instances stay invisible to the probe, which only scans held and running rows.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task CheckAsync_WhenOnlyCompletedInstancesAreOld_ShouldReportHealthy()
    {
        var clock = new ManualTimeProvider(BaseTime);
        var store = CreateStore(clock);
        var correlation = CreateCorrelation("workspace-3");
        await store.SaveAsync(SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState(), 0))
            .ConfigureAwait(false);
        await store.CompleteAsync(SagaCompleteItem.From(correlation, 1)).ConfigureAwait(false);

        clock.Advance(TimeSpan.FromHours(48));
        var result = await CreateCheck(store, clock).CheckAsync().ConfigureAwait(false);

        result.Status.Should().Be(DiagnosticStatus.Healthy);
        result.Data!["stuckHeld"].Should().Be(0);
        result.Data["stuckRunning"].Should().Be(0);
    }

    /// <summary>
    ///     Verifies a host without a saga store reports unhealthy instead of throwing.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task CheckAsync_WhenNoStoreRegistered_ShouldReportUnhealthy()
    {
        var check = new SagaStuckInstancesDiagnosticCheck(new StubServiceProvider());

        var result = await check.CheckAsync().ConfigureAwait(false);

        result.Status.Should().Be(DiagnosticStatus.Unhealthy);
    }

    /// <summary>
    ///     Creates an in-memory saga store sharing the test clock.
    /// </summary>
    /// <param name="clock">The clock stamping saga row times.</param>
    /// <returns>The saga store under test.</returns>
    private static InMemorySagaStore CreateStore(TimeProvider clock)
    {
        return new InMemorySagaStore(new SystemTextJsonMessageSerializer(), clock);
    }

    /// <summary>
    ///     Creates the probe with a provider holding the store, default options, and the test clock.
    /// </summary>
    /// <param name="store">The saga store the probe inspects.</param>
    /// <param name="clock">The clock the probe measures ages with.</param>
    /// <returns>The configured probe.</returns>
    private static SagaStuckInstancesDiagnosticCheck CreateCheck(InMemorySagaStore store, TimeProvider clock)
    {
        var services = new StubServiceProvider();
        services.Add(typeof(ISagaStore), store);
        services.Add(typeof(SagaStuckInstancesOptions), new SagaStuckInstancesOptions());
        services.Add(typeof(TimeProvider), clock);

        return new SagaStuckInstancesDiagnosticCheck(services);
    }

    /// <summary>
    ///     Saves a held saga instance with a stable reason.
    /// </summary>
    /// <param name="store">The saga store receiving the row.</param>
    /// <param name="correlationId">The correlation identifier.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    private static Task SaveHeldAsync(InMemorySagaStore store, string correlationId)
    {
        var item = SagaSaveItem<TestSagaState>.From(
            CreateCorrelation(correlationId),
            new TestSagaState(),
            0) with
        {
            Status = SagaStatus.Held,
            StatusReason = "retention-hold"
        };

        return store.SaveAsync(item);
    }

    /// <summary>
    ///     Saves a running saga instance.
    /// </summary>
    /// <param name="store">The saga store receiving the row.</param>
    /// <param name="correlationId">The correlation identifier.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    private static Task SaveRunningAsync(InMemorySagaStore store, string correlationId)
    {
        return store.SaveAsync(
            SagaSaveItem<TestSagaState>.From(CreateCorrelation(correlationId), new TestSagaState(), 0));
    }

    /// <summary>
    ///     Creates a saga correlation for the shared test definition.
    /// </summary>
    /// <param name="correlationId">The correlation identifier.</param>
    /// <returns>The saga correlation.</returns>
    private static SagaCorrelation CreateCorrelation(string correlationId)
    {
        return new SagaCorrelation
        {
            CorrelationId = correlationId,
            SagaDefinitionId = "erasure"
        };
    }

    private sealed class StubServiceProvider : IServiceProvider
    {
        private readonly Dictionary<Type, object?> _services = new();

        public void Add(Type type, object? instance)
        {
            _services[type] = instance;
        }

        public object? GetService(Type serviceType)
        {
            return _services.TryGetValue(serviceType, out var service) ? service : null;
        }
    }

    private sealed class TestSagaState
    {
        public int Step { get; set; }
    }
}
