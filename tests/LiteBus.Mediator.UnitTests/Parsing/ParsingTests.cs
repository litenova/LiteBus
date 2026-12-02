using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Events;
using LiteBus.Events.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Parsing;
using LiteBus.Queries;
using LiteBus.Queries.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Mediator.UnitTests.Parsing;

/// <summary>
///     Covers inbound parsing in the validator stage: slot publication on success, the invalid path on failure,
///     coexistence with validators and guards, and parsing on the query and event axes.
/// </summary>
public sealed class ParsingTests
{
    [Fact]
    public async Task A_valid_parse_reaches_the_handler_through_the_parsed_slot()
    {
        var provider = BuildOrderProvider(typeof(SubmitParsedOrderParser));

        var result = await provider.GetRequiredService<ICommandMediator>()
            .SendAsync(new SubmitParsedOrderCommand { Symbol = "ACME", QuantityText = "2" }).ConfigureAwait(false);

        // The handler answers from the parsed value, so the result proves the slot carried the parser's output
        // rather than the raw primitives.
        result.Should().Be("ordered:ACME:2");
    }

    [Fact]
    public async Task An_invalid_parse_stops_before_the_handler_and_reports_Invalid()
    {
        var recorder = new CompletionRecorder();
        var provider = BuildOrderProvider(recorder, typeof(SubmitParsedOrderParser));

        var command = new SubmitParsedOrderCommand { Symbol = null, QuantityText = "2" };

        var act = async () => await provider.GetRequiredService<ICommandMediator>()
            .SendAsync(command).ConfigureAwait(false);

        await act.Should().ThrowAsync<LiteBusMessageInvalidException>()
            .WithMessage("*the symbol must be supplied*").ConfigureAwait(false);

        // A parse failure is a validation failure, so it travels the exact validator path: no handler, an Invalid
        // outcome for completion observers, and the collected failures on the exception.
        command.HandlerRan.Should().BeFalse();
        recorder.Observed.Should().ContainSingle().Which.Context.Outcome.Should().Be(MediationOutcome.Invalid);
    }

    [Fact]
    public async Task Parser_and_validator_failures_are_collected_together()
    {
        var provider = BuildOrderProvider(typeof(SubmitParsedOrderParser), typeof(SubmitParsedOrderValidator));

        var act = async () => await provider.GetRequiredService<ICommandMediator>()
            .SendAsync(new SubmitParsedOrderCommand { Symbol = null, QuantityText = "many" }).ConfigureAwait(false);

        // The parser reports the missing symbol and the unparsable quantity while the validator reports the missing
        // symbol again: nothing is deduplicated, because each failure names its own source.
        var thrown = await act.Should().ThrowAsync<LiteBusMessageInvalidException>().ConfigureAwait(false);

        thrown.Which.Failures.Should().HaveCount(3);
        thrown.Which.Failures.Select(failure => failure.Code).Should().BeEquivalentTo("SYMBOL", "QUANTITY", "SYMBOL");
    }

    [Fact]
    public async Task A_guard_refusal_stops_before_any_parser_runs()
    {
        var provider = BuildOrderProvider(typeof(SubmitParsedOrderGuard), typeof(SubmitParsedOrderParser));

        var command = new SubmitParsedOrderCommand { Symbol = null, QuantityText = "many", IsPermitted = false };

        var act = async () => await provider.GetRequiredService<ICommandMediator>()
            .SendAsync(command).ConfigureAwait(false);

        await act.Should().ThrowAsync<LiteBusMessageDeniedException>().ConfigureAwait(false);

        // The parser never ran, so an unauthorized caller learns nothing about the message contents, not even that
        // they were malformed.
        command.StagesRun.Should().Equal("guard");
        command.HandlerRan.Should().BeFalse();
    }

    [Fact]
    public async Task A_valid_query_parse_reaches_the_handler()
    {
        var provider = BuildSearchProvider(typeof(SearchParsedOrdersParser));

        var result = await provider.GetRequiredService<IQueryMediator>()
            .QueryAsync(new SearchParsedOrdersQuery { QueryText = "  acme " }).ConfigureAwait(false);

        // The trimmed term proves the handler read the parsed search rather than the raw query text.
        result.Should().Be("found:acme");
    }

    [Fact]
    public async Task An_invalid_query_parse_reports_Invalid()
    {
        var provider = BuildSearchProvider(typeof(SearchParsedOrdersParser));

        var act = async () => await provider.GetRequiredService<IQueryMediator>()
            .QueryAsync(new SearchParsedOrdersQuery { QueryText = "  " }).ConfigureAwait(false);

        await act.Should().ThrowAsync<LiteBusMessageInvalidException>()
            .WithMessage("*a search term must be supplied*").ConfigureAwait(false);
    }

    [Fact]
    public async Task A_valid_event_parse_reaches_the_handler()
    {
        var provider = BuildPlacedProvider(typeof(ParsedOrderPlacedParser));

        var @event = new ParsedOrderPlacedEvent { Payload = "order-7" };

        await provider.GetRequiredService<IEventMediator>().PublishAsync(@event).ConfigureAwait(false);

        @event.HandlerRan.Should().BeTrue();
        @event.SeenOrderId.Should().Be("order-7");
    }

    [Fact]
    public async Task An_invalid_event_parse_reports_Invalid_without_running_the_handler()
    {
        var provider = BuildPlacedProvider(typeof(ParsedOrderPlacedParser));

        var @event = new ParsedOrderPlacedEvent { Payload = "  " };

        var act = async () => await provider.GetRequiredService<IEventMediator>()
            .PublishAsync(@event).ConfigureAwait(false);

        await act.Should().ThrowAsync<LiteBusMessageInvalidException>()
            .WithMessage("*the payload must name an order*").ConfigureAwait(false);

        @event.HandlerRan.Should().BeFalse();
    }

    /// <summary>
    ///     Builds a provider for <see cref="SubmitParsedOrderCommand" /> with the given pre-stage handlers registered.
    /// </summary>
    /// <param name="stageTypes">The guards, validators, or parsers to register.</param>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildOrderProvider(params Type[] stageTypes)
    {
        return BuildOrderProvider(new CompletionRecorder(), stageTypes);
    }

    /// <summary>
    ///     Builds a provider for <see cref="SubmitParsedOrderCommand" /> with a recorder observing the completion stage.
    /// </summary>
    /// <param name="recorder">The recorder registered for completion observation.</param>
    /// <param name="stageTypes">The guards, validators, or parsers to register.</param>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildOrderProvider(CompletionRecorder recorder, params Type[] stageTypes)
    {
        var services = new ServiceCollection();
        services.AddSingleton(recorder);

        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });

            registry.AddCommands(builder =>
            {
                builder.Register<SubmitParsedOrderCommand>();
                builder.Register<SubmitParsedOrderHandler>();
                builder.Register<SubmitParsedOrderCompletionHandler>();

                foreach (var stageType in stageTypes)
                {
                    builder.Register(stageType);
                }
            });
        });

        RegisterParsedMessageSlot(services);

        return services.BuildServiceProvider();
    }

    /// <summary>
    ///     Builds a provider for <see cref="SearchParsedOrdersQuery" /> with the given parsers registered.
    /// </summary>
    /// <param name="stageTypes">The parsers to register.</param>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildSearchProvider(params Type[] stageTypes)
    {
        var services = new ServiceCollection();

        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });

            registry.AddQueries(builder =>
            {
                builder.Register<SearchParsedOrdersQuery>();
                builder.Register<SearchParsedOrdersHandler>();

                foreach (var stageType in stageTypes)
                {
                    builder.Register(stageType);
                }
            });
        });

        RegisterParsedMessageSlot(services);

        return services.BuildServiceProvider();
    }

    /// <summary>
    ///     Builds a provider for <see cref="ParsedOrderPlacedEvent" /> with the given parsers registered.
    /// </summary>
    /// <param name="stageTypes">The parsers to register.</param>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildPlacedProvider(params Type[] stageTypes)
    {
        var services = new ServiceCollection();

        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });

            registry.AddEvents(builder =>
            {
                builder.Register<ParsedOrderPlacedEvent>();
                builder.Register<ParsedOrderPlacedHandler>();

                foreach (var stageType in stageTypes)
                {
                    builder.Register(stageType);
                }
            });
        });

        RegisterParsedMessageSlot(services);

        return services.BuildServiceProvider();
    }

    /// <summary>
    ///     Registers the scoped parsed-message carrier the messaging module registers in production.
    /// </summary>
    /// <param name="services">The service collection being composed.</param>
    /// <remarks>
    ///     The production registration lives in the messaging module build, outside this slice. Registering the
    ///     same open-generic mapping here keeps these tests self-sufficient: when production registers it too, the
    ///     container resolves the same implementation either way.
    /// </remarks>
    private static void RegisterParsedMessageSlot(IServiceCollection services)
    {
        services.AddScoped(typeof(IParsedMessage<>), typeof(ParsedMessage<>));
    }
}
