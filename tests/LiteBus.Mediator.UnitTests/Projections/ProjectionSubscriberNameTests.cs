using LiteBus.Events;
using LiteBus.Events.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;
using LiteBus.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Mediator.UnitTests.Projections;

/// <summary>
///     Verifies that projection handler adapters appear in the composition model under the subscriber name
///     their projection declares, and that ordinary handlers keep their attribute name or unnamed fallback.
/// </summary>
[Collection("Sequential")]
public sealed class ProjectionSubscriberNameTests : LiteBusTestBase
{
    /// <summary>
    ///     Verifies that a projection carrying the attribute appears with the declared name, not the registration name.
    /// </summary>
    [Fact]
    public void AttributedProjection_AppearsInCompositionModel_WithDeclaredSubscriberName()
    {
        var model = BuildModel();

        var entry = model.Handlers.Should().ContainSingle(entry =>
            entry.MessageType == typeof(LedgerEntryPlaced) &&
            entry.HandlerType == typeof(StatelessProjectionHandler<BookOpenItem, string, LedgerEntryPlaced>)).Subject;

        entry.SubscriberName.Should().Be("banking.book-open-item-on-entry-posted");
    }

    /// <summary>
    ///     Verifies that a projection without the attribute appears with the name passed at registration.
    /// </summary>
    [Fact]
    public void ExplicitlyNamedProjection_AppearsInCompositionModel_WithRegistrationName()
    {
        var model = BuildModel();

        var entry = model.Handlers.Should().ContainSingle(entry =>
            entry.MessageType == typeof(LedgerEntryPlaced) &&
            entry.HandlerType == typeof(StatefulProjectionHandler<OpenItemCount, string, LedgerEntryPlaced>)).Subject;

        entry.SubscriberName.Should().Be("open-items");
    }

    /// <summary>
    ///     Verifies that the composition entry and the handler descriptor agree on the projection names.
    /// </summary>
    [Fact]
    public void ProjectionAdapters_CarryRegistrationNamesOnDescriptors()
    {
        var provider = BuildProvider();

        var registry = provider.GetRequiredService<IMessageRegistry>();
        var namesByHandler = registry.Find(typeof(LedgerEntryPlaced))!
            .Handlers.ToDictionary(handler => handler.HandlerType, handler => handler.SubscriberName);

        namesByHandler[typeof(StatelessProjectionHandler<BookOpenItem, string, LedgerEntryPlaced>)]
            .Should().Be("banking.book-open-item-on-entry-posted");
        namesByHandler[typeof(StatefulProjectionHandler<OpenItemCount, string, LedgerEntryPlaced>)]
            .Should().Be("open-items");
    }

    /// <summary>
    ///     Verifies that an ordinary handler with the attribute keeps its name while one without stays unnamed.
    /// </summary>
    [Fact]
    public void OrdinaryHandlers_KeepAttributeNameAndUnnamedFallback()
    {
        var model = BuildModel();

        var clerk = model.Handlers.Should().ContainSingle(entry =>
            entry.MessageType == typeof(LedgerEntryPlaced) &&
            entry.HandlerType == typeof(LedgerClerkHandler)).Subject;
        var auditor = model.Handlers.Should().ContainSingle(entry =>
            entry.MessageType == typeof(LedgerEntryPlaced) &&
            entry.HandlerType == typeof(LedgerAuditorHandler)).Subject;

        clerk.SubscriberName.Should().Be("ledger.clerk");
        auditor.SubscriberName.Should().BeNull();
    }

    /// <summary>
    ///     Builds the provider hosting the ledger projections and ordinary handlers.
    /// </summary>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildProvider()
    {
        return new ServiceCollection()
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddEvents(events =>
                {
                    events.Register<LedgerEntryPlaced>();
                    events.Register<LedgerClerkHandler>();
                    events.Register<LedgerAuditorHandler>();
                });
                registry.AddProjections(projections =>
                {
                    projections.UseInMemoryStorage();
                    projections.RegisterStateless<BookOpenItemProjection, BookOpenItem, string, LedgerEntryPlaced>(
                        "book.open-item-fallback");
                    projections.RegisterStateful<OpenItemsProjection, OpenItemCount, string, LedgerEntryPlaced>(
                        "open-items");
                });
            })
            .BuildServiceProvider();
    }

    /// <summary>
    ///     Captures the composition model for the ledger projections and ordinary handlers.
    /// </summary>
    /// <returns>The resolved composition model.</returns>
    private static ICompositionModel BuildModel()
    {
        return BuildProvider().GetRequiredService<ICompositionModel>();
    }

    /// <summary>
    ///     An event observed by the ledger projections and ordinary handlers.
    /// </summary>
    private sealed record LedgerEntryPlaced(string OrderId) : IEvent;

    /// <summary>
    ///     A read model holding one open order line.
    /// </summary>
    private sealed record BookOpenItem(string OrderId);

    /// <summary>
    ///     A read model counting open order lines.
    /// </summary>
    private sealed record OpenItemCount(int Total);

    /// <summary>
    ///     A projection that declares its subscriber name with the attribute.
    /// </summary>
    [SubscriberName("banking.book-open-item-on-entry-posted")]
    private sealed class BookOpenItemProjection : IProjection<BookOpenItem, string, LedgerEntryPlaced>
    {
        /// <inheritdoc />
        public IReadOnlyList<ProjectionWrite<BookOpenItem, string>> Project(LedgerEntryPlaced message)
        {
            return [new ProjectionWrite<BookOpenItem, string>.InsertIfAbsent(message.OrderId, new BookOpenItem(message.OrderId))];
        }
    }

    /// <summary>
    ///     A projection that takes its subscriber name from its registration.
    /// </summary>
    private sealed class OpenItemsProjection : IStatefulProjection<OpenItemCount, string, LedgerEntryPlaced>
    {
        /// <inheritdoc />
        public IReadOnlyList<string> KeysFor(LedgerEntryPlaced message)
        {
            return [message.OrderId];
        }

        /// <inheritdoc />
        public OpenItemCount? Apply(string key, OpenItemCount? current, LedgerEntryPlaced message)
        {
            return new OpenItemCount((current?.Total ?? 0) + 1);
        }
    }

    /// <summary>
    ///     An ordinary handler that declares its subscriber name with the attribute.
    /// </summary>
    [SubscriberName("ledger.clerk")]
    private sealed class LedgerClerkHandler : IEventHandler<LedgerEntryPlaced>
    {
        /// <inheritdoc />
        public Task HandleAsync(LedgerEntryPlaced message, CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     An ordinary handler that declares no subscriber name.
    /// </summary>
    private sealed class LedgerAuditorHandler : IEventHandler<LedgerEntryPlaced>
    {
        /// <inheritdoc />
        public Task HandleAsync(LedgerEntryPlaced message, CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }
}
