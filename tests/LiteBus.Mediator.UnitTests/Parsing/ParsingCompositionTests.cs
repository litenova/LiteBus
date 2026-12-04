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
}
