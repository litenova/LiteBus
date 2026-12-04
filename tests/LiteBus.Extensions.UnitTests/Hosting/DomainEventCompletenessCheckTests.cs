using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Events;
using LiteBus.Events.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox;
using LiteBus.Outbox.Storage.InMemory;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Extensions.Microsoft.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Extensions.UnitTests.Hosting;

/// <summary>
///     Covers the opt-in domain-event completeness check in host validation.
/// </summary>
public sealed class DomainEventCompletenessCheckTests
{
    /// <summary>
    ///     Confirms the completeness check is off by default: a translated event with a contract and no handler passes.
    /// </summary>
    [Fact]
    public void Validate_CompletenessOff_TranslatedEventWithoutHandlerShouldPass()
    {
        using var provider = BuildProvider(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });
            registry.AddEvents(events => events.Register<TranslatedOrderEvent>());
            registry.AddOutbox(outbox =>
            {
                outbox.Contracts.Register<TranslatedOrderEvent>("test.completeness.translated");
                outbox.UseInMemoryStorage();
                outbox.StageCollectedEvents();
                outbox.TranslateDomainEvent<TranslatedOrderEvent>(static _ => []);
            });
        });

        var act = () => provider.ValidateLiteBusHost();

        act.Should().NotThrow();
    }

    /// <summary>
    ///     Confirms a translated event with a contract and a handler passes when completeness is on.
    /// </summary>
    [Fact]
    public void Validate_CompletenessOn_TranslatedEventWithHandlerShouldPass()
    {
        using var provider = BuildProvider(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });
            registry.AddEvents(events =>
            {
                events.Register<TranslatedOrderEvent>();
                events.Register<TranslatedOrderEventHandler>();
            });
            registry.AddOutbox(outbox =>
            {
                outbox.Contracts.Register<TranslatedOrderEvent>("test.completeness.translated");
                outbox.UseInMemoryStorage();
                outbox.StageCollectedEvents();
                outbox.TranslateDomainEvent<TranslatedOrderEvent>(static _ => []);
            });
        });

        var act = () => provider.ValidateLiteBusHost(CompletenessOptions());

        act.Should().NotThrow();
    }

    /// <summary>
    ///     Confirms a translated event with a contract and no handler fails naming the event when completeness is on.
    /// </summary>
    [Fact]
    public void Validate_CompletenessOn_TranslatedEventWithoutHandlerShouldNameEvent()
    {
        using var provider = BuildProvider(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });
            registry.AddEvents(events => events.Register<TranslatedOrderEvent>());
            registry.AddOutbox(outbox =>
            {
                outbox.Contracts.Register<TranslatedOrderEvent>("test.completeness.translated");
                outbox.UseInMemoryStorage();
                outbox.StageCollectedEvents();
                outbox.TranslateDomainEvent<TranslatedOrderEvent>(static _ => []);
            });
        });

        var act = () => provider.ValidateLiteBusHost(CompletenessOptions());

        var exception = act.Should().Throw<LiteBusHostValidationException>().Which;
        exception.Failures.Should().ContainSingle(failure =>
            failure.Contains(nameof(TranslatedOrderEvent), StringComparison.Ordinal)
            && failure.Contains("no handler", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Confirms a published event with a contract and no handler fails naming the event when completeness is on.
    /// </summary>
    [Fact]
    public void Validate_CompletenessOn_PublishedEventWithoutHandlerShouldNameEvent()
    {
        using var provider = BuildProvider(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });
            registry.AddEvents(events => events.Register<PublishedOrderEvent>());
            registry.AddOutbox(outbox =>
            {
                outbox.Contracts.Register<PublishedOrderEvent>("test.completeness.published");
                outbox.UseInMemoryStorage();
                outbox.StageCollectedEvents();
                outbox.PublishDomainEventInProcess<PublishedOrderEvent>();
            });
        });

        var act = () => provider.ValidateLiteBusHost(CompletenessOptions());

        var exception = act.Should().Throw<LiteBusHostValidationException>().Which;
        exception.Failures.Should().ContainSingle(failure =>
            failure.Contains(nameof(PublishedOrderEvent), StringComparison.Ordinal)
            && failure.Contains("no handler", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Confirms an ignored event with a contract and no handler passes when completeness is on.
    /// </summary>
    [Fact]
    public void Validate_CompletenessOn_IgnoredEventWithoutHandlerShouldPass()
    {
        using var provider = BuildProvider(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });
            registry.AddEvents(events => events.Register<IgnoredOrderEvent>());
            registry.AddOutbox(outbox =>
            {
                outbox.Contracts.Register<IgnoredOrderEvent>("test.completeness.ignored");
                outbox.UseInMemoryStorage();
                outbox.StageCollectedEvents();
                outbox.IgnoreDomainEvent<IgnoredOrderEvent>();
            });
        });

        var act = () => provider.ValidateLiteBusHost(CompletenessOptions());

        act.Should().NotThrow();
    }

    /// <summary>
    ///     Confirms the completeness check passes silently when the outbox stages no collected events.
    /// </summary>
    [Fact]
    public void Validate_CompletenessOn_WithoutOutboxDecisionsShouldPass()
    {
        using var provider = BuildProvider(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });
        });

        var act = () => provider.ValidateLiteBusHost(CompletenessOptions());

        act.Should().NotThrow();
    }

    /// <summary>
    ///     Confirms two decisions for one event fail naming the event and both kinds.
    /// </summary>
    [Fact]
    public void Validate_CompletenessOn_DuplicateDecisionsShouldNameEventAndKinds()
    {
        using var provider = BuildProvider(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });
            registry.Modules.Register(new StubDecisionsModule(
            [
                ("Test.Domain.DuplicateEvent", "Translate"),
                ("Test.Domain.DuplicateEvent", "PublishInProcess"),
            ]));
        });

        var act = () => provider.ValidateLiteBusHost(CompletenessOptions());

        var exception = act.Should().Throw<LiteBusHostValidationException>().Which;
        exception.Failures.Should().ContainSingle(failure =>
            failure.Contains("Test.Domain.DuplicateEvent", StringComparison.Ordinal)
            && failure.Contains("Translate", StringComparison.Ordinal)
            && failure.Contains("PublishInProcess", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Confirms a decision with an unknown kind fails naming the event and the kind.
    /// </summary>
    [Fact]
    public void Validate_CompletenessOn_UnknownDecisionKindShouldNameEventAndKind()
    {
        using var provider = BuildProvider(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });
            registry.Modules.Register(new StubDecisionsModule(
            [
                ("Test.Domain.UndecidedEvent", "Broadcast"),
            ]));
        });

        var act = () => provider.ValidateLiteBusHost(CompletenessOptions());

        var exception = act.Should().Throw<LiteBusHostValidationException>().Which;
        exception.Failures.Should().ContainSingle(failure =>
            failure.Contains("Test.Domain.UndecidedEvent", StringComparison.Ordinal)
            && failure.Contains("Broadcast", StringComparison.Ordinal));
    }

    private static LiteBusHostValidationOptions CompletenessOptions()
    {
        return new LiteBusHostValidationOptions { ValidateDomainEventCompleteness = true };
    }

    private static ServiceProvider BuildProvider(Action<ILiteBusBuilder> configure)
    {
        var services = new ServiceCollection();
        services.AddLiteBus(configure);

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true,
        });
    }

    private sealed record TranslatedOrderEvent(Guid OrderId) : IEvent;

    private sealed record PublishedOrderEvent(Guid OrderId) : IEvent;

    private sealed record IgnoredOrderEvent(Guid OrderId) : IEvent;

    private sealed class TranslatedOrderEventHandler : IEventHandler<TranslatedOrderEvent>
    {
        public Task HandleAsync(TranslatedOrderEvent message, CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }

    private sealed class StubDecisionsModule : IModule
    {
        private readonly IReadOnlyList<(string EventType, string Kind)> _entries;

        public StubDecisionsModule(IReadOnlyList<(string EventType, string Kind)> entries)
        {
            _entries = entries;
        }

        public void Build(IModuleConfiguration configuration)
        {
            configuration.DependencyRegistry.RegisterCollection(DependencyDescriptor.ForCollection(
                typeof(ICompositionSectionContributor),
                new StubDecisionsSection(_entries)));
        }
    }

    private sealed class StubDecisionsSection : ICompositionSectionContributor
    {
        private readonly IReadOnlyList<(string EventType, string Kind)> _entries;

        public StubDecisionsSection(IReadOnlyList<(string EventType, string Kind)> entries)
        {
            _entries = entries;
        }

        public string SectionName => "outbox-domain-events";

        public object? GetData()
        {
            List<SortedDictionary<string, object?>> decisions = [];

            foreach (var entry in _entries)
            {
                decisions.Add(new SortedDictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["eventType"] = entry.EventType,
                    ["kind"] = entry.Kind,
                });
            }

            return new SortedDictionary<string, object?>(StringComparer.Ordinal)
            {
                ["decisions"] = decisions,
                ["undecidedPolicy"] = "StageAsIs",
            };
        }
    }
}
