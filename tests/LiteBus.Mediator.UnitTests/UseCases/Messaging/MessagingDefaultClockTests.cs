using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace LiteBus.Mediator.UnitTests.UseCases.Messaging;

/// <summary>
///     Verifies the precedence between the host clock, the LiteBus default clock, and an explicit messaging clock.
/// </summary>
public sealed class MessagingDefaultClockTests
{
    [Fact]
    public void Host_TimeProvider_wins_over_the_LiteBus_default()
    {
        var hostClock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 5, 8, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(hostClock);
        services.AddLiteBus(registry => registry.AddMessaging(_ => { }));

        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<TimeProvider>().Should().BeSameAs(hostClock);
    }

    [Fact]
    public void UseTimeProvider_wins_over_the_host_registration()
    {
        var hostClock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 5, 8, 0, 0, TimeSpan.Zero));
        var configuredClock = new FakeTimeProvider(new DateTimeOffset(2027, 2, 6, 9, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(hostClock);
        services.AddLiteBus(registry => registry.AddMessaging(messaging => messaging.UseTimeProvider(configuredClock)));

        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<TimeProvider>().Should().BeSameAs(configuredClock);
    }
}
