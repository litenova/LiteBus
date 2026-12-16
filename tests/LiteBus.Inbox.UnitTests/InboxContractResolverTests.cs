using LiteBus.Commands.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Inbox.Abstractions;
using LiteBus.Inbox.Storage.InMemory;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Inbox.UnitTests;

/// <summary>
///     Verifies inbox contract lookup honors the declared message type and
///     <see cref="InboxModuleBuilder.UseContractResolver" /> reaches the envelope factory.
/// </summary>
public sealed class InboxContractResolverTests
{
    /// <summary>
    ///     Verifies <see cref="InboxEnvelopeFactory.CreateAsync" /> uses the explicit
    ///     <see cref="InboxAcceptItem.MessageType" /> for contract lookup when no resolver is registered.
    /// </summary>
    [Fact]
    public async Task CreateAsync_WhenMessageTypeSupplied_ShouldUseDeclaredContractWhenNoResolverRegistered()
    {
        var registry = new MessageContractRegistry();
        registry.Register<DeclaredCommand>("orders.commands.declared", 1);
        var factory = CreateFactory(registry);

        var envelope = await factory.CreateAsync(CreateItem(typeof(DeclaredCommand))).ConfigureAwait(false);

        envelope.ContractName.Should().Be("orders.commands.declared");
        envelope.ContractVersion.Should().Be(1);
    }

    /// <summary>
    ///     Verifies <see cref="InboxEnvelopeFactory.CreateBatchAsync" /> uses the explicit
    ///     <see cref="InboxAcceptItem.MessageType" /> for contract lookup when no resolver is registered.
    /// </summary>
    [Fact]
    public async Task CreateBatchAsync_WhenMessageTypeSupplied_ShouldUseDeclaredContractWhenNoResolverRegistered()
    {
        var registry = new MessageContractRegistry();
        registry.Register<DeclaredCommand>("orders.commands.declared", 1);
        var factory = CreateFactory(registry);

        var envelopes = await factory.CreateBatchAsync([CreateItem(typeof(DeclaredCommand))]).ConfigureAwait(false);

        envelopes.Should().ContainSingle();
        envelopes[0].ContractName.Should().Be("orders.commands.declared");
        envelopes[0].ContractVersion.Should().Be(1);
    }

    /// <summary>
    ///     Verifies the runtime message type still drives contract lookup when no explicit
    ///     <see cref="InboxAcceptItem.MessageType" /> is supplied.
    /// </summary>
    [Fact]
    public async Task CreateAsync_WhenMessageTypeNotSupplied_ShouldUseRuntimeContract()
    {
        var registry = new MessageContractRegistry();
        registry.Register<DeclaredCommand>("orders.commands.declared", 1);
        registry.Register<ExtendedCommand>("orders.commands.extended", 2);
        var factory = CreateFactory(registry);

        var envelope = await factory.CreateAsync(InboxAcceptItem.From(CreateMessage())).ConfigureAwait(false);

        envelope.ContractName.Should().Be("orders.commands.extended");
        envelope.ContractVersion.Should().Be(2);
    }

    /// <summary>
    ///     Verifies a registered resolver overrides the declared type selected for contract lookup.
    /// </summary>
    [Fact]
    public async Task CreateAsync_WhenResolverRegistered_ShouldUseResolverContractType()
    {
        var registry = new MessageContractRegistry();
        registry.Register<DeclaredCommand>("orders.commands.declared", 1);
        registry.Register<ExtendedCommand>("orders.commands.extended", 2);
        var factory = CreateFactory(registry, new RuntimeTypeContractResolver());

        var envelope = await factory.CreateAsync(CreateItem(typeof(DeclaredCommand))).ConfigureAwait(false);

        envelope.ContractName.Should().Be("orders.commands.extended");
        envelope.ContractVersion.Should().Be(2);
    }

    /// <summary>
    ///     Verifies the builder collects the resolver registered through
    ///     <see cref="InboxModuleBuilder.UseContractResolver" />.
    /// </summary>
    [Fact]
    public void UseContractResolver_ShouldCollectRegisteredResolver()
    {
        var resolver = new DeclaredTypeMessageContractResolver();
        var builder = new InboxModuleBuilder();

        builder.CollectContractResolver().Should().BeNull();
        builder.UseContractResolver(resolver).Should().BeSameAs(builder);
        builder.CollectContractResolver().Should().BeSameAs(resolver);
    }

    /// <summary>
    ///     Verifies <see cref="InboxModuleBuilder.UseContractResolver" /> rejects a
    ///     <see langword="null" /> resolver.
    /// </summary>
    [Fact]
    public void UseContractResolver_WhenResolverIsNull_ShouldThrow()
    {
        var builder = new InboxModuleBuilder();

        var act = () => builder.UseContractResolver(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies a resolver registered through the inbox module resolves from the container
    ///     and drives the container-resolved envelope factory.
    /// </summary>
    [Fact]
    public async Task ContractResolver_WhenRegisteredThroughInboxModule_ShouldResolveFromContainerAndDriveFactory()
    {
        var resolver = new RuntimeTypeContractResolver();

        using var provider = new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ =>
                {
                });

                registry.AddInbox(inbox =>
                {
                    inbox.Contracts.Register<DeclaredCommand>("orders.commands.declared", 1);
                    inbox.Contracts.Register<ExtendedCommand>("orders.commands.extended", 2);
                    inbox.UseInMemoryStorage();
                    inbox.UseContractResolver(resolver);
                });
            })
            .BuildServiceProvider();

        provider.GetRequiredService<IMessageContractResolver>().Should().BeSameAs(resolver);

        var factory = provider.GetRequiredService<IInboxEnvelopeFactory>();
        var envelope = await factory.CreateAsync(CreateItem(typeof(DeclaredCommand))).ConfigureAwait(false);

        envelope.ContractName.Should().Be("orders.commands.extended");
        envelope.ContractVersion.Should().Be(2);
    }

    /// <summary>
    ///     Creates the envelope factory under test.
    /// </summary>
    /// <param name="registry">The contract registry holding the command contracts.</param>
    /// <param name="resolver">The optional contract resolver passed to the factory.</param>
    /// <returns>The envelope factory.</returns>
    private static InboxEnvelopeFactory CreateFactory(
        MessageContractRegistry registry,
        IMessageContractResolver? resolver = null)
    {
        return new InboxEnvelopeFactory(
            registry,
            new SystemTextJsonMessageSerializer(),
            TimeProvider.System,
            payloadProtector: null,
            contractTypeResolver: resolver);
    }

    /// <summary>
    ///     Creates the runtime message instance used by the contract lookup tests.
    /// </summary>
    /// <returns>The extended command instance.</returns>
    private static ExtendedCommand CreateMessage()
    {
        return new ExtendedCommand { OrderId = Guid.NewGuid(), Note = "note" };
    }

    /// <summary>
    ///     Creates a batch item carrying the extended message instance and an explicit declared type.
    /// </summary>
    /// <param name="messageType">The explicit declared type stored on the item.</param>
    /// <returns>The acceptance item under test.</returns>
    private static InboxAcceptItem CreateItem(Type messageType)
    {
        return InboxAcceptItem.From(CreateMessage(), messageType);
    }

    /// <summary>
    ///     Command type registered under the declared contract name in the contract lookup tests.
    /// </summary>
    private record DeclaredCommand : ICommand
    {
        /// <summary>
        ///     Gets the order identifier carried by the command.
        /// </summary>
        public Guid OrderId { get; init; }
    }

    /// <summary>
    ///     Runtime command type whose instance is accepted under the declared contract in the tests.
    /// </summary>
    private sealed record ExtendedCommand : DeclaredCommand
    {
        /// <summary>
        ///     Gets the note carried by the extended command.
        /// </summary>
        public string Note { get; init; } = string.Empty;
    }

    /// <summary>
    ///     Contract resolver that always selects the runtime message type for contract lookup.
    /// </summary>
    private sealed class RuntimeTypeContractResolver : IMessageContractResolver
    {
        /// <inheritdoc />
        public Type ResolveContractType(Type declaredType, object message)
        {
            ArgumentNullException.ThrowIfNull(declaredType);
            ArgumentNullException.ThrowIfNull(message);
            return message.GetType();
        }
    }
}
