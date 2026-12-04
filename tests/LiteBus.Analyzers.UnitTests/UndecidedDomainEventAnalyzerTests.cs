namespace LiteBus.Analyzers.UnitTests;

/// <summary>
///     Tests for the <see cref="UndecidedDomainEventAnalyzer" /> rule.
/// </summary>
public sealed class UndecidedDomainEventAnalyzerTests
{
    /// <summary>
    ///     The outbox builder and projection stubs the rule matches by metadata name.
    /// </summary>
    private const string BuilderStub = """
        using System;
        using System.Collections.Generic;

        namespace LiteBus.Outbox.Abstractions
        {
            public sealed class OutboxModuleBuilder
            {
                public OutboxModuleBuilder RequireDomainEventDecision() => this;
                public OutboxModuleBuilder IgnoreDomainEvent<TEvent>() where TEvent : notnull => this;
                public OutboxModuleBuilder TranslateDomainEvent<TEvent>(Func<TEvent, IReadOnlyList<object>> translate) where TEvent : notnull => this;
                public OutboxModuleBuilder StageDomainEvent<TEvent>() where TEvent : notnull => this;
                public OutboxModuleBuilder PublishDomainEventInProcess<TEvent>() where TEvent : notnull => this;
            }
        }

        namespace LiteBus.Projections.Abstractions
        {
            public interface IProjection<TReadModel, TKey, in TEvent>
            {
                IReadOnlyList<string> Project(TEvent message);
            }
        }
        """;

    /// <summary>
    ///     Verifies a bare domain event produces LB1031 while required decisions are on.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task BareEventWhileRequired_ProducesDiagnostic()
    {
        const string source = """
            using LiteBus.Events.Abstractions;

            """ + BuilderStub + """
            public sealed record {|#0:OrderPlaced|}(int OrderId) : IEvent;

            public static class ModuleConfiguration
            {
                public static void Configure(LiteBus.Outbox.Abstractions.OutboxModuleBuilder outbox)
                {
                    outbox.RequireDomainEventDecision();
                }
            }
            """;

        return AnalyzerTest.VerifyDiagnosticAsync<UndecidedDomainEventAnalyzer>(
            source,
            DiagnosticDescriptors.UndecidedDomainEvent,
            0,
            "OrderPlaced");
    }

    /// <summary>
    ///     Verifies a bare domain event stays silent while required decisions are off.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task BareEventWhileNotRequired_ProducesNoDiagnostic()
    {
        const string source = """
            using LiteBus.Events.Abstractions;

            """ + BuilderStub + """
            public sealed record OrderPlaced(int OrderId) : IEvent;
            """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<UndecidedDomainEventAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies an event with a handler implementation stays silent while required decisions are on.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task EventWithHandler_ProducesNoDiagnostic()
    {
        const string source = """
            using System.Threading;
            using System.Threading.Tasks;
            using LiteBus.Events.Abstractions;

            """ + BuilderStub + """
            public sealed record OrderPlaced(int OrderId) : IEvent;

            public sealed class OrderPlacedHandler : IEventHandler<OrderPlaced>
            {
                public Task HandleAsync(OrderPlaced message, CancellationToken cancellationToken = default)
                {
                    return Task.CompletedTask;
                }
            }

            public static class ModuleConfiguration
            {
                public static void Configure(LiteBus.Outbox.Abstractions.OutboxModuleBuilder outbox)
                {
                    outbox.RequireDomainEventDecision();
                }
            }
            """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<UndecidedDomainEventAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies an event with a projection implementation stays silent while required decisions are on.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task EventWithProjection_ProducesNoDiagnostic()
    {
        const string source = """
            using System.Collections.Generic;
            using LiteBus.Events.Abstractions;

            """ + BuilderStub + """
            public sealed record OrderPlaced(int OrderId) : IEvent;

            public sealed record OrderDocument(string Id);

            public sealed class OrderPlacedProjection : LiteBus.Projections.Abstractions.IProjection<OrderDocument, string, OrderPlaced>
            {
                public IReadOnlyList<string> Project(OrderPlaced message)
                {
                    return new List<string>();
                }
            }

            public static class ModuleConfiguration
            {
                public static void Configure(LiteBus.Outbox.Abstractions.OutboxModuleBuilder outbox)
                {
                    outbox.RequireDomainEventDecision();
                }
            }
            """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<UndecidedDomainEventAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies an event with a translator implementation stays silent while required decisions are on.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task EventWithTranslator_ProducesNoDiagnostic()
    {
        const string source = """
            using System.Collections.Generic;
            using System.Threading;
            using System.Threading.Tasks;
            using LiteBus.Events.Abstractions;
            using LiteBus.Messaging.Abstractions;

            """ + BuilderStub + """
            public sealed record OrderPlaced(int OrderId) : IEvent;

            public sealed class OrderPlacedTranslator : IDomainEventTranslator<OrderPlaced>
            {
                public ValueTask<IReadOnlyList<object>> TranslateAsync(
                    OrderPlaced domainEvent,
                    DomainEventTranslationContext context,
                    CancellationToken cancellationToken)
                {
                    return new ValueTask<IReadOnlyList<object>>(new List<object>());
                }
            }

            public static class ModuleConfiguration
            {
                public static void Configure(LiteBus.Outbox.Abstractions.OutboxModuleBuilder outbox)
                {
                    outbox.RequireDomainEventDecision();
                }
            }
            """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<UndecidedDomainEventAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies a translated event stays silent while required decisions are on.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task TranslatedEvent_ProducesNoDiagnostic()
    {
        const string source = """
            using System.Collections.Generic;
            using LiteBus.Events.Abstractions;

            """ + BuilderStub + """
            public sealed record OrderPlaced(int OrderId) : IEvent;

            public static class ModuleConfiguration
            {
                public static void Configure(LiteBus.Outbox.Abstractions.OutboxModuleBuilder outbox)
                {
                    outbox.RequireDomainEventDecision();
                    outbox.TranslateDomainEvent<OrderPlaced>(static _ => new List<object>());
                }
            }
            """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<UndecidedDomainEventAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies an ignored event stays silent while required decisions are on.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task IgnoredEvent_ProducesNoDiagnostic()
    {
        const string source = """
            using LiteBus.Events.Abstractions;

            """ + BuilderStub + """
            public sealed record OrderPlaced(int OrderId) : IEvent;

            public static class ModuleConfiguration
            {
                public static void Configure(LiteBus.Outbox.Abstractions.OutboxModuleBuilder outbox)
                {
                    outbox.RequireDomainEventDecision();
                    outbox.IgnoreDomainEvent<OrderPlaced>();
                }
            }
            """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<UndecidedDomainEventAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies a staged event stays silent while required decisions are on.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task StagedEvent_ProducesNoDiagnostic()
    {
        const string source = """
            using LiteBus.Events.Abstractions;

            """ + BuilderStub + """
            public sealed record OrderPlaced(int OrderId) : IEvent;

            public static class ModuleConfiguration
            {
                public static void Configure(LiteBus.Outbox.Abstractions.OutboxModuleBuilder outbox)
                {
                    outbox.RequireDomainEventDecision();
                    outbox.StageDomainEvent<OrderPlaced>();
                }
            }
            """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<UndecidedDomainEventAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies an event published in process stays silent while required decisions are on.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task PublishedInProcessEvent_ProducesNoDiagnostic()
    {
        const string source = """
            using LiteBus.Events.Abstractions;

            """ + BuilderStub + """
            public sealed record OrderPlaced(int OrderId) : IEvent;

            public static class ModuleConfiguration
            {
                public static void Configure(LiteBus.Outbox.Abstractions.OutboxModuleBuilder outbox)
                {
                    outbox.RequireDomainEventDecision();
                    outbox.PublishDomainEventInProcess<OrderPlaced>();
                }
            }
            """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<UndecidedDomainEventAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies a type outside the event shape stays silent while required decisions are on.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task NonEventType_ProducesNoDiagnostic()
    {
        const string source = BuilderStub + """
            public sealed record OrderPlaced(int OrderId);

            public static class ModuleConfiguration
            {
                public static void Configure(LiteBus.Outbox.Abstractions.OutboxModuleBuilder outbox)
                {
                    outbox.RequireDomainEventDecision();
                }
            }
            """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<UndecidedDomainEventAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies an abstract event shape stays silent while required decisions are on.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task AbstractEvent_ProducesNoDiagnostic()
    {
        const string source = """
            using LiteBus.Events.Abstractions;

            """ + BuilderStub + """
            public abstract record BasePlaced(int OrderId) : IEvent;

            public static class ModuleConfiguration
            {
                public static void Configure(LiteBus.Outbox.Abstractions.OutboxModuleBuilder outbox)
                {
                    outbox.RequireDomainEventDecision();
                }
            }
            """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<UndecidedDomainEventAnalyzer>(source);
    }
}
