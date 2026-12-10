using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Parsing;
using LiteBus.Runtime.Abstractions.Exceptions;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Mediator.UnitTests.Parsing;

/// <summary>
///     Covers the startup composition check that every parsed payload a handler requests has exactly one parser.
/// </summary>
public sealed class ParsingCompositionTests
{
    [Fact]
    public void A_handler_without_a_matching_parser_fails_composition()
    {
        var services = new ServiceCollection();

        var act = () => services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });

            registry.AddCommands(builder =>
            {
                builder.Register<UnparsedOrderCommand>();
                builder.Register<UnparsedOrderHandler>();
            });
        });

        // The handler injects IParsedMessage<ParsedOrder> but no parser produces it for UnparsedOrderCommand, so
        // the first read would fail. Composition names the handler, the message, and the missing payload instead.
        act.Should().Throw<PipelineContractException>()
            .WithMessage("*UnparsedOrderHandler*UnparsedOrderCommand*IParsedMessage*ParsedOrder*");
    }

    [Fact]
    public void Two_parsers_for_one_payload_fail_composition()
    {
        var services = new ServiceCollection();

        var act = () => services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });

            registry.AddCommands(builder =>
            {
                builder.Register<SubmitParsedOrderCommand>();
                builder.Register<SubmitParsedOrderHandler>();
                builder.Register<SubmitParsedOrderParser>();
                builder.Register<DuplicateSubmitParsedOrderParser>();
            });
        });

        // Two parsers would each publish a ParsedOrder and the second would silently overwrite the first.
        act.Should().Throw<PipelineContractException>()
            .WithMessage("*DuplicateSubmitParsedOrderParser*SubmitParsedOrderParser*");
    }

    [Fact]
    public void A_handler_with_exactly_one_parser_composes()
    {
        var services = new ServiceCollection();

        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });

            registry.AddCommands(builder =>
            {
                builder.Register<SubmitParsedOrderCommand>();
                builder.Register<SubmitParsedOrderHandler>();
                builder.Register<SubmitParsedOrderParser>();
            });
        });

        services.AddScoped(typeof(IParsedMessage<>), typeof(ParsedMessage<>));

        var act = () => services.BuildServiceProvider();

        act.Should().NotThrow();
    }

    [Fact]
    public void A_handler_requesting_a_closed_generic_payload_with_only_a_different_closure_parser_fails_composition()
    {
        var services = new ServiceCollection();

        var act = () => services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });

            registry.AddCommands(builder =>
            {
                builder.Register<ParsedStringPayloadCommand>();
                builder.Register<ParsedStringPayloadHandler>();
                builder.Register<ParsedIntPayloadParser>();
            });
        });

        // The handler reads ParsedValue<string> but the only parser produces ParsedValue<int>: a different
        // closed slot, so composition fails instead of matching both closures to one open definition.
        act.Should().Throw<PipelineContractException>()
            .WithMessage("*ParsedStringPayloadHandler*ParsedStringPayloadCommand*");
    }

    [Fact]
    public void Two_parsers_for_different_closed_generic_payloads_compose_for_one_handler()
    {
        var services = new ServiceCollection();

        var act = () => services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });

            registry.AddCommands(builder =>
            {
                builder.Register<ParsedStringPayloadCommand>();
                builder.Register<ParsedStringPayloadHandler>();
                builder.Register<ParsedStringPayloadParser>();
                builder.Register<ParsedIntPayloadParser>();
            });
        });

        // The handler reads exactly one closure; the int parser serves a different slot and is not a duplicate.
        act.Should().NotThrow();
    }

    [Fact]
    public void A_completion_handler_without_a_matching_parser_fails_composition()
    {
        var services = new ServiceCollection();

        var act = () => services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });

            registry.AddCommands(builder =>
            {
                builder.Register<CompletionObservedCommand>();
                builder.Register<CompletionObservedHandler>();
                builder.Register<CompletionParsedHandler>();
            });
        });

        act.Should().Throw<PipelineContractException>()
            .WithMessage("*CompletionParsedHandler*CompletionObservedCommand*");
    }

    [Fact]
    public void A_post_handler_without_a_matching_parser_fails_composition()
    {
        var services = new ServiceCollection();

        var act = () => services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });

            registry.AddCommands(builder =>
            {
                builder.Register<CompletionObservedCommand>();
                builder.Register<CompletionObservedHandler>();
                builder.Register<PostParsedHandler>();
            });
        });

        act.Should().Throw<PipelineContractException>()
            .WithMessage("*PostParsedHandler*CompletionObservedCommand*");
    }

    [Fact]
    public void An_error_handler_without_a_matching_parser_fails_composition()
    {
        var services = new ServiceCollection();

        var act = () => services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });

            registry.AddCommands(builder =>
            {
                builder.Register<CompletionObservedCommand>();
                builder.Register<CompletionObservedHandler>();
                builder.Register<ErrorParsedHandler>();
            });
        });

        act.Should().Throw<PipelineContractException>()
            .WithMessage("*ErrorParsedHandler*CompletionObservedCommand*");
    }

    [Fact]
    public void A_handler_with_a_parser_registered_for_its_base_type_composes()
    {
        var services = new ServiceCollection();

        var act = () => services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });

            registry.AddCommands(builder =>
            {
                builder.Register<BaseParsedCommand>();
                builder.Register<BaseParsedCommandHandler>();
                builder.Register<BaseParsedCommandParser>();
                builder.Register<DerivedParsedCommand>();
                builder.Register<DerivedParsedHandler>();
            });
        });

        // The base parser links to the derived command as an indirect pre-stage handler, so it is the derived
        // handler's one matching parser.
        act.Should().NotThrow();
    }

    [Fact]
    public void Every_offender_is_named_when_several_handlers_lack_parsers()
    {
        var services = new ServiceCollection();

        var act = () => services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });

            registry.AddCommands(builder =>
            {
                builder.Register<UnparsedOrderCommand>();
                builder.Register<UnparsedOrderHandler>();
                builder.Register<SecondUnparsedCommand>();
                builder.Register<SecondUnparsedHandler>();
            });
        });

        var exception = act.Should().Throw<PipelineContractException>().Which;
        exception.Message.Should().Contain(nameof(UnparsedOrderHandler));
        exception.Message.Should().Contain(nameof(SecondUnparsedHandler));
        exception.Message.Should().Contain(nameof(UnparsedOrderCommand));
        exception.Message.Should().Contain(nameof(SecondUnparsedCommand));
    }
}
