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
    ///     An <c>.editorconfig</c> that opts this compilation in to LB1031 with no composition call.
    /// </summary>
    private const string RequireDecisionEnabled = """
                                                  is_global = true
                                                  litebus_require_domain_event_decision = true
                                                  """;

    /// <summary>
    ///     A per-file <c>.editorconfig</c> section that opts in to LB1031 with no composition call.
    /// </summary>
    private const string RequireDecisionEnabledPerTree = """
                                                       [*.cs]
                                                       litebus_require_domain_event_decision = true
                                                       """;

    /// <summary>
    ///     An <c>.editorconfig</c> that opts this compilation out of LB1031.
    /// </summary>
    private const string RequireDecisionDisabled = """
                                                   is_global = true
                                                   litebus_require_domain_event_decision = false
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
    /// <summary>
    ///     Verifies a bare domain event with no composition call produces LB1031 when the compilation opts in
    ///     through <c>.editorconfig</c>.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task BareEventWithEditorConfigOptIn_ProducesDiagnostic()
    {
        const string source = """
            using LiteBus.Events.Abstractions;

            """ + BuilderStub + """
            public sealed record {|#0:OrderPlaced|}(int OrderId) : IEvent;
            """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<UndecidedDomainEventAnalyzer>(
            source,
            RequireDecisionEnabled,
            (DiagnosticDescriptors.UndecidedDomainEvent, 0, ["OrderPlaced"]));
    }

    /// <summary>
    ///     Verifies a bare domain event with no composition call produces LB1031 when a per-file
    ///     <c>.editorconfig</c> section opts in.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task BareEventWithPerTreeEditorConfigOptIn_ProducesDiagnostic()
    {
        const string source = """
            using LiteBus.Events.Abstractions;

            """ + BuilderStub + """
            public sealed record {|#0:OrderPlaced|}(int OrderId) : IEvent;
            """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<UndecidedDomainEventAnalyzer>(
            source,
            RequireDecisionEnabledPerTree,
            (DiagnosticDescriptors.UndecidedDomainEvent, 0, ["OrderPlaced"]));
    }

    /// <summary>
    ///     Verifies a bare domain event with no composition call stays silent when the compilation opts out
    ///     through <c>.editorconfig</c>.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task BareEventWithEditorConfigOptOut_ProducesNoDiagnostic()
    {
        const string source = """
            using LiteBus.Events.Abstractions;

            """ + BuilderStub + """
            public sealed record OrderPlaced(int OrderId) : IEvent;
            """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<UndecidedDomainEventAnalyzer>(source, RequireDecisionDisabled);
    }

    /// <summary>
    ///     Verifies a present <c>.editorconfig</c> opt-out decides ahead of an in-compilation
    ///     <c>RequireDomainEventDecision()</c> call.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task BareEventWithRequireCallButEditorConfigDisabled_ProducesNoDiagnostic()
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
                }
            }
            """;

        return AnalyzerTest.VerifyWithEditorConfigAsync<UndecidedDomainEventAnalyzer>(source, RequireDecisionDisabled);
    }

    /// <summary>
    ///     Verifies a bare record struct domain event produces LB1031 while required decisions are on.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task BareRecordStructEventWhileRequired_ProducesDiagnostic()
    {
        const string source = """
            using LiteBus.Events.Abstractions;

            """ + BuilderStub + """
            public record struct {|#0:OrderPlaced|}(int OrderId) : IEvent;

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
    ///     Verifies a record struct event with a record struct handler stays silent while required decisions are on.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task RecordStructEventWithRecordStructHandler_ProducesNoDiagnostic()
    {
        const string source = """
            using System.Threading;
            using System.Threading.Tasks;
            using LiteBus.Events.Abstractions;

            """ + BuilderStub + """
            public record struct OrderPlaced(int OrderId) : IEvent;

            public record struct OrderPlacedHandler(int Sentinel) : IEventHandler<OrderPlaced>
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
    ///     Verifies that stateful, enriched stateless, and enriched stateful projections count as subscriptions and
    ///     suppress LB1031.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task StatefulAndEnrichedProjections_SuppressLB1031()
    {
        const string source = """
            using System.Collections.Generic;
            using LiteBus.Events.Abstractions;

            """ + BuilderStub + """
            namespace LiteBus.Projections.Abstractions
            {
                public sealed record ProjectionWrite<TReadModel, TKey>;

                public interface IStatefulProjection<TReadModel, TKey, in TEvent>
                    where TReadModel : class where TKey : notnull where TEvent : notnull
                {
                    IReadOnlyList<TKey> KeysFor(TEvent message);
                    TReadModel? Apply(TKey key, TReadModel? current, TEvent message);
                }

                public interface IEnrichedProjection<TReadModel, TKey, in TEvent, in TContext>
                    where TReadModel : class where TKey : notnull where TEvent : notnull
                {
                    IReadOnlyList<ProjectionWrite<TReadModel, TKey>> Project(TEvent message, TContext context);
                }

                public interface IEnrichedStatefulProjection<TReadModel, TKey, in TEvent, in TContext>
                    where TReadModel : class where TKey : notnull where TEvent : notnull
                {
                    IReadOnlyList<TKey> KeysFor(TEvent message, TContext context);
                    TReadModel? Apply(TKey key, TReadModel? current, TEvent message, TContext context);
                }
            }

            public sealed record StatefulEvent(int Id) : IEvent;
            public sealed record EnrichedEvent(int Id) : IEvent;
            public sealed record EnrichedStatefulEvent(int Id) : IEvent;
            public sealed record SummaryRow(int Id);
            public sealed record LookupContext(string Name);

            public sealed class StatefulHandler : LiteBus.Projections.Abstractions.IStatefulProjection<SummaryRow, int, StatefulEvent>
            {
                public IReadOnlyList<int> KeysFor(StatefulEvent message) => [message.Id];
                public SummaryRow? Apply(int key, SummaryRow? current, StatefulEvent message) => new(key);
            }

            public sealed class EnrichedHandler : LiteBus.Projections.Abstractions.IEnrichedProjection<SummaryRow, int, EnrichedEvent, LookupContext>
            {
                public IReadOnlyList<LiteBus.Projections.Abstractions.ProjectionWrite<SummaryRow, int>> Project(EnrichedEvent message, LookupContext context) => [];
            }

            public sealed class EnrichedStatefulHandler : LiteBus.Projections.Abstractions.IEnrichedStatefulProjection<SummaryRow, int, EnrichedStatefulEvent, LookupContext>
            {
                public IReadOnlyList<int> KeysFor(EnrichedStatefulEvent message, LookupContext context) => [message.Id];
                public SummaryRow? Apply(int key, SummaryRow? current, EnrichedStatefulEvent message, LookupContext context) => new(key);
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
}
