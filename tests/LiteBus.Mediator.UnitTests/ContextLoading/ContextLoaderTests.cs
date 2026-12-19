using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Events;
using LiteBus.Events.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Queries;
using LiteBus.Queries.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Mediator.UnitTests.ContextLoading;

/// <summary>
///     Covers context loading in the stage after pre-handlers: ordering against the parser, a direct pre-handler,
///     and the declared hold acquisition, parser chaining into the loader, exclusion from evaluation, composition
///     validation, the query and event axes, and fault translation with hold release.
/// </summary>
public sealed class ContextLoaderTests
{
    [Fact]
    public async Task A_marker_loader_runs_after_the_parser_the_direct_pre_handler_and_the_hold_acquire()
    {
        var recorder = new ContextLoadRecorder();
        var provider = BuildLoadedOrderProvider(recorder, new RecordingHoldProvider(recorder));

        var command = new LoadedOrderCommand { Symbol = "ACME", QuantityText = "2", Key = "order-1" };

        var result = await provider.GetRequiredService<ICommandMediator>()
            .SendAsync(command).ConfigureAwait(false);

        // The result proves the whole chain: the loader read the parsed order the validator-stage parser
        // published, and the handler read the context the loader produced from it.
        result.Should().Be("ACME:2");
        command.HandlerRan.Should().BeTrue();

        // The parser runs in validation, the recorded pre-handler and the hold acquisition run in the pre-handler
        // stage (the recorded one at the default priority, the hold at its reserved priority), and only then does
        // the loader registered for the shared marker interface run, before the main handler.
        recorder.Stages.Should().Equal("parser", "pre-handler", "hold", "loader", "main");
    }

    [Fact]
    public async Task EvaluateAsync_does_not_invoke_the_context_loader()
    {
        var recorder = new ContextLoadRecorder();
        var provider = BuildLoadedOrderProvider(recorder, new RecordingHoldProvider(recorder));

        var decision = await provider.GetRequiredService<ICommandMediator>()
            .EvaluateAsync(new LoadedOrderCommand { Symbol = "ACME", QuantityText = "2" }).ConfigureAwait(false);

        decision.IsAllowed.Should().BeTrue();

        // Evaluation runs the decision stages only. The loader acts on a message that is going to be handled, so
        // answering "may I" must not load its context, and the pre-handler, hold, and main handler stay out too.
        recorder.Stages.Should().NotContain("loader");
        recorder.Stages.Should().NotContain("pre-handler");
        recorder.Stages.Should().NotContain("hold");
        recorder.Stages.Should().NotContain("main");
    }

    [Fact]
    public async Task A_query_loader_supplies_the_context_the_query_handler_reads()
    {
        var provider = BuildLoadedSearchProvider();

        var result = await provider.GetRequiredService<IQueryMediator>()
            .QueryAsync(new LoadedSearchQuery { Term = "acme" }).ConfigureAwait(false);

        result.Should().Be("loaded:acme");
    }

    [Fact]
    public async Task An_event_loader_supplies_the_context_the_event_handler_reads()
    {
        var provider = BuildLoadedPlacedProvider();

        var @event = new LoadedPlacedEvent();

        await provider.GetRequiredService<IEventMediator>().PublishAsync(@event).ConfigureAwait(false);

        @event.HandlerRan.Should().BeTrue();
        @event.SeenContext.Should().Be("loaded:event");
    }

    [Fact]
    public void A_handler_without_a_matching_loader_fails_composition()
    {
        var services = new ServiceCollection();

        var act = () => services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });

            registry.AddCommands(builder =>
            {
                builder.Register<LoadedOrderCommand>();
                builder.Register<LoadedOrderHandler>();
            });
        });

        // The handler injects IMessageContext<LoadedOrderContext> but no loader produces it for
        // LoadedOrderCommand, so the first read would fail. Composition names the handler, the message, and the
        // missing context instead.
        act.Should().Throw<PipelineContractException>()
            .WithMessage("*LoadedOrderHandler*LoadedOrderCommand*IMessageContext*LoadedOrderContext*");
    }

    [Fact]
    public void Two_loaders_for_one_context_fail_composition()
    {
        var services = new ServiceCollection();
        services.AddSingleton(new ContextLoadRecorder());

        var act = () => services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });

            registry.AddCommands(builder =>
            {
                builder.Register<LoadedOrderCommand>();
                builder.Register<LoadedOrderHandler>();
                builder.Register<LoadedOrderParser>();
                builder.Register<SharedLoadedOrderLoader>();
                builder.Register<DuplicateSharedLoadedOrderLoader>();
            });
        });

        // Two loaders would each publish a LoadedOrderContext and the second to run would silently overwrite
        // the first.
        act.Should().Throw<PipelineContractException>()
            .WithMessage("*DuplicateSharedLoadedOrderLoader*SharedLoadedOrderLoader*");
    }

    [Fact]
    public void A_handler_with_a_loader_registered_for_a_marker_interface_composes()
    {
        var services = new ServiceCollection();
        services.AddSingleton(new ContextLoadRecorder());

        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });

            registry.AddCommands(builder =>
            {
                builder.Register<LoadedOrderCommand>();
                builder.Register<LoadedOrderHandler>();
                builder.Register<LoadedOrderParser>();
                builder.Register<SharedLoadedOrderLoader>();
            });
        });

        var act = () => services.BuildServiceProvider();

        // The loader is registered for the shared marker interface the command implements, which links to the
        // command as an indirect pre-stage handler, so it is the handler's one matching loader.
        act.Should().NotThrow();
    }

    [Fact]
    public async Task A_loader_fault_is_classified_as_a_refusal_and_releases_the_hold()
    {
        var recorder = new ContextLoadRecorder();
        var holds = new RecordingHoldProvider(recorder);
        var services = new ServiceCollection();
        services.AddSingleton(recorder);
        services.AddSingleton<IHoldProvider>(holds);

        var provider = services
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(messaging =>
                {
                    messaging.UseHolds();
                    messaging.UseFaultRefusalClassifier<ContextLoadConflictClassifier>();
                });

                registry.AddCommands(builder =>
                {
                    builder.Register<ThrowingLoadedCommand>();
                    builder.Register<ThrowingLoadedHandler>();
                    builder.Register<ThrowingLoadedLoader>();
                    builder.Register<ThrowingLoadedHoldDefinition>();
                });
            })
            .BuildServiceProvider();

        var failing = new ThrowingLoadedCommand { ShouldThrow = true };

        var act = async () => await provider.GetRequiredService<ICommandMediator>()
            .SendAsync(failing).ConfigureAwait(false);

        // The loader throws the recognized conflict after the hold was acquired, so the fault ends the mediation
        // as the classified refusal instead of reaching the caller as a bare exception.
        var thrown = await act.Should().ThrowAsync<LiteBusMessageDeniedException>().ConfigureAwait(false);
        thrown.Which.Code.Should().Be("CONTEXT_CONFLICT");
        failing.HandlerRan.Should().BeFalse();

        // The hold release runs in the completion stage on every outcome, so the faulted mediation freed its key.
        holds.ActiveHolds.Should().Be(0);

        var retry = new ThrowingLoadedCommand();
        var result = await provider.GetRequiredService<ICommandMediator>()
            .SendAsync(retry).ConfigureAwait(false);

        result.Should().Be("loaded");
        retry.HandlerRan.Should().BeTrue();
        holds.ActiveHolds.Should().Be(0);
    }

    /// <summary>
    ///     Builds a provider for <see cref="LoadedOrderCommand" /> with holds, its parser, a recording direct
    ///     pre-handler, and the marker-interface loader registered.
    /// </summary>
    /// <param name="recorder">The recorder shared with every stage.</param>
    /// <param name="holds">The hold provider recording each acquisition.</param>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildLoadedOrderProvider(ContextLoadRecorder recorder, RecordingHoldProvider holds)
    {
        var services = new ServiceCollection();
        services.AddSingleton(recorder);
        services.AddSingleton<IHoldProvider>(holds);

        return services
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(messaging => messaging.UseHolds());

                registry.AddCommands(builder =>
                {
                    builder.Register<LoadedOrderCommand>();
                    builder.Register<LoadedOrderHandler>();
                    builder.Register<LoadedOrderParser>();
                    builder.Register<LoadedOrderPreHandler>();
                    builder.Register<SharedLoadedOrderLoader>();
                    builder.Register<LoadedOrderHoldDefinition>();
                });
            })
            .BuildServiceProvider();
    }

    /// <summary>
    ///     Builds a provider for <see cref="LoadedSearchQuery" /> with its loader registered.
    /// </summary>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildLoadedSearchProvider()
    {
        var services = new ServiceCollection();

        return services
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });

                registry.AddQueries(builder =>
                {
                    builder.Register<LoadedSearchQuery>();
                    builder.Register<LoadedSearchHandler>();
                    builder.Register<LoadedSearchLoader>();
                });
            })
            .BuildServiceProvider();
    }

    /// <summary>
    ///     Builds a provider for <see cref="LoadedPlacedEvent" /> with its loader registered.
    /// </summary>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildLoadedPlacedProvider()
    {
        var services = new ServiceCollection();

        return services
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });

                registry.AddEvents(builder =>
                {
                    builder.Register<LoadedPlacedEvent>();
                    builder.Register<LoadedPlacedHandler>();
                    builder.Register<LoadedPlacedLoader>();
                });
            })
            .BuildServiceProvider();
    }
}

/// <summary>
///     Records the stage names a context-loading mediation ran, in the order they ran.
/// </summary>
internal sealed class ContextLoadRecorder
{
    /// <summary>
    ///     Gets the stage names that ran, in the order they ran.
    /// </summary>
    public List<string> Stages { get; } = [];
}

/// <summary>
///     The context value the test loaders load for a mediation.
/// </summary>
internal sealed class LoadedOrderContext
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="LoadedOrderContext" /> class.
    /// </summary>
    /// <param name="value">The loaded value.</param>
    public LoadedOrderContext(string value)
    {
        Value = value;
    }

    /// <summary>
    ///     Gets the loaded value.
    /// </summary>
    public string Value { get; }
}

/// <summary>
///     Marker interface a command carries so one loader registered for the marker covers every command
///     implementing it.
/// </summary>
internal interface ISharedLoadedCommand : ICommand
{
    /// <summary>
    ///     Gets the key the command holds its pipeline hold on.
    /// </summary>
    string Key { get; }
}

/// <summary>
///     A command carrying raw boundary primitives a parser turns into a <see cref="ParsedLoadedOrder" /> and a
///     hold key the hold acquisition runs on.
/// </summary>
internal sealed class LoadedOrderCommand : ISharedLoadedCommand, ICommand<string>
{
    /// <summary>
    ///     Gets or sets the key the command holds its pipeline hold on.
    /// </summary>
    public string Key { get; set; } = "order-1";

    /// <summary>
    ///     Gets or sets the raw symbol text, which must be supplied to be well-formed.
    /// </summary>
    public string? Symbol { get; set; }

    /// <summary>
    ///     Gets or sets the raw quantity text, which must parse as a whole number.
    /// </summary>
    public string? QuantityText { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether the main handler ran.
    /// </summary>
    public bool HandlerRan { get; set; }
}

/// <summary>
///     The strongly-typed order a parser produces from a <see cref="LoadedOrderCommand" />.
/// </summary>
internal sealed class ParsedLoadedOrder
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ParsedLoadedOrder" /> class.
    /// </summary>
    /// <param name="symbol">The validated symbol.</param>
    /// <param name="quantity">The parsed quantity.</param>
    public ParsedLoadedOrder(string symbol, int quantity)
    {
        Symbol = symbol;
        Quantity = quantity;
    }

    /// <summary>
    ///     Gets the validated symbol.
    /// </summary>
    public string Symbol { get; }

    /// <summary>
    ///     Gets the parsed quantity.
    /// </summary>
    public int Quantity { get; }
}

/// <summary>
///     Parses a <see cref="LoadedOrderCommand" /> into a <see cref="ParsedLoadedOrder" /> during the validator stage.
/// </summary>
internal sealed class LoadedOrderParser : ICommandParser<LoadedOrderCommand, ParsedLoadedOrder>
{
    /// <summary>
    ///     The recorder shared with the test.
    /// </summary>
    private readonly ContextLoadRecorder _recorder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="LoadedOrderParser" /> class.
    /// </summary>
    /// <param name="recorder">The recorder shared with the test.</param>
    public LoadedOrderParser(ContextLoadRecorder recorder)
    {
        _recorder = recorder;
    }

    /// <inheritdoc />
    public Task<ParseResult<ParsedLoadedOrder>> ParseAsync(
        LoadedOrderCommand message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        _recorder.Stages.Add("parser");

        List<ValidationFailure>? failures = null;

        if (string.IsNullOrWhiteSpace(message.Symbol))
        {
            failures = [new ValidationFailure("the symbol must be supplied", nameof(LoadedOrderCommand.Symbol), "SYMBOL")];
        }

        if (!int.TryParse(message.QuantityText, out var quantity))
        {
            (failures ??= []).Add(
                new ValidationFailure(
                    "the quantity must be a whole number",
                    nameof(LoadedOrderCommand.QuantityText),
                    "QUANTITY"));
        }

        return Task.FromResult<ParseResult<ParsedLoadedOrder>>(
            failures is null
                ? ParseResult.Valid(new ParsedLoadedOrder(message.Symbol!, quantity))
                : ParseResult.Invalid<ParsedLoadedOrder>(failures));
    }
}

/// <summary>
///     Declares the exclusive hold of <see cref="LoadedOrderCommand" /> on its key.
/// </summary>
internal sealed class LoadedOrderHoldDefinition : IHoldDefinition<LoadedOrderCommand>
{
    /// <inheritdoc />
    public HoldDeclaration Hold => HoldDeclaration.Exclusive<LoadedOrderCommand>(command => command.Key);
}

/// <summary>
///     A hold provider recording each acquisition and tracking how many holds stay active, standing in for an
///     application hold store.
/// </summary>
internal sealed class RecordingHoldProvider : IHoldProvider
{
    /// <summary>
    ///     The recorder shared with the test.
    /// </summary>
    private readonly ContextLoadRecorder _recorder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="RecordingHoldProvider" /> class.
    /// </summary>
    /// <param name="recorder">The recorder shared with the test.</param>
    public RecordingHoldProvider(ContextLoadRecorder recorder)
    {
        _recorder = recorder;
    }

    /// <summary>
    ///     Gets the number of acquired holds that have not been released yet.
    /// </summary>
    public int ActiveHolds { get; private set; }

    /// <inheritdoc />
    public Task<IAsyncDisposable> AcquireAsync(
        HoldAcquireRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        _recorder.Stages.Add("hold");
        ActiveHolds++;

        return Task.FromResult<IAsyncDisposable>(new RecordingLease(this));
    }

    /// <summary>
    ///     Marks one acquired hold as released.
    /// </summary>
    private void Release()
    {
        ActiveHolds--;
    }

    /// <summary>
    ///     A lease that releases its hold on the recording provider when disposed.
    /// </summary>
    private sealed class RecordingLease : IAsyncDisposable
    {
        /// <summary>
        ///     The provider the lease releases its hold on.
        /// </summary>
        private readonly RecordingHoldProvider _provider;

        /// <summary>
        ///     Indicates whether the lease already released its hold.
        /// </summary>
        private int _released;

        /// <summary>
        ///     Initializes a new instance of the <see cref="RecordingLease" /> class.
        /// </summary>
        /// <param name="provider">The provider the lease releases its hold on.</param>
        public RecordingLease(RecordingHoldProvider provider)
        {
            _provider = provider;
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                _provider.Release();
            }

            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>
///     Records that it ran, standing in for a direct pre-handler registered for the concrete command.
/// </summary>
internal sealed class LoadedOrderPreHandler : ICommandPreHandler<LoadedOrderCommand>
{
    /// <summary>
    ///     The recorder shared with the test.
    /// </summary>
    private readonly ContextLoadRecorder _recorder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="LoadedOrderPreHandler" /> class.
    /// </summary>
    /// <param name="recorder">The recorder shared with the test.</param>
    public LoadedOrderPreHandler(ContextLoadRecorder recorder)
    {
        _recorder = recorder;
    }

    /// <inheritdoc />
    public Task PreHandleAsync(LoadedOrderCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        _recorder.Stages.Add("pre-handler");

        return Task.CompletedTask;
    }
}

/// <summary>
///     Loads the context for every command implementing <see cref="ISharedLoadedCommand" /> from the parsed order
///     the validator-stage parser published.
/// </summary>
internal sealed class SharedLoadedOrderLoader : ICommandContextLoader<ISharedLoadedCommand, LoadedOrderContext>
{
    /// <summary>
    ///     The parsed order the validator-stage parser published for this mediation.
    /// </summary>
    private readonly IParsedMessage<ParsedLoadedOrder> _parsed;

    /// <summary>
    ///     The recorder shared with the test.
    /// </summary>
    private readonly ContextLoadRecorder _recorder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SharedLoadedOrderLoader" /> class.
    /// </summary>
    /// <param name="parsed">The parsed order the validator-stage parser published for this mediation.</param>
    /// <param name="recorder">The recorder shared with the test.</param>
    public SharedLoadedOrderLoader(IParsedMessage<ParsedLoadedOrder> parsed, ContextLoadRecorder recorder)
    {
        _parsed = parsed;
        _recorder = recorder;
    }

    /// <inheritdoc />
    public Task<LoadedOrderContext> LoadAsync(ISharedLoadedCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        _recorder.Stages.Add("loader");

        return Task.FromResult(new LoadedOrderContext($"{_parsed.Value.Symbol}:{_parsed.Value.Quantity}"));
    }
}

/// <summary>
///     A second loader producing <see cref="LoadedOrderContext" /> for commands implementing
///     <see cref="ISharedLoadedCommand" />.
/// </summary>
/// <remarks>
///     Registered alongside <see cref="SharedLoadedOrderLoader" /> to prove composition fails when two loaders
///     produce one context for one message, since the second publish would silently overwrite the first.
/// </remarks>
internal sealed class DuplicateSharedLoadedOrderLoader : ICommandContextLoader<ISharedLoadedCommand, LoadedOrderContext>
{
    /// <summary>
    ///     The recorder shared with the test.
    /// </summary>
    private readonly ContextLoadRecorder _recorder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="DuplicateSharedLoadedOrderLoader" /> class.
    /// </summary>
    /// <param name="recorder">The recorder shared with the test.</param>
    public DuplicateSharedLoadedOrderLoader(ContextLoadRecorder recorder)
    {
        _recorder = recorder;
    }

    /// <inheritdoc />
    public Task<LoadedOrderContext> LoadAsync(ISharedLoadedCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        _recorder.Stages.Add("loader");

        return Task.FromResult(new LoadedOrderContext("duplicate"));
    }
}

/// <summary>
///     Handles a <see cref="LoadedOrderCommand" /> using the context loaded for the mediation.
/// </summary>
internal sealed class LoadedOrderHandler : ICommandHandler<LoadedOrderCommand, string>
{
    /// <summary>
    ///     The context the context-load stage loader published for this mediation.
    /// </summary>
    private readonly IMessageContext<LoadedOrderContext> _context;

    /// <summary>
    ///     The recorder shared with the test.
    /// </summary>
    private readonly ContextLoadRecorder _recorder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="LoadedOrderHandler" /> class.
    /// </summary>
    /// <param name="context">The context the loader published for this mediation.</param>
    /// <param name="recorder">The recorder shared with the test.</param>
    public LoadedOrderHandler(IMessageContext<LoadedOrderContext> context, ContextLoadRecorder recorder)
    {
        _context = context;
        _recorder = recorder;
    }

    /// <inheritdoc />
    public Task<string> HandleAsync(LoadedOrderCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        _recorder.Stages.Add("main");
        message.HandlerRan = true;

        return Task.FromResult(_context.Value.Value);
    }
}

/// <summary>
///     A query whose handler reads the context its loader loads.
/// </summary>
internal sealed class LoadedSearchQuery : IQuery<string>
{
    /// <summary>
    ///     Gets or sets the search term the loader reads.
    /// </summary>
    public string Term { get; set; } = "acme";
}

/// <summary>
///     Loads the context for a <see cref="LoadedSearchQuery" /> from the query term.
/// </summary>
internal sealed class LoadedSearchLoader : IQueryContextLoader<LoadedSearchQuery, LoadedOrderContext>
{
    /// <inheritdoc />
    public Task<LoadedOrderContext> LoadAsync(LoadedSearchQuery message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        return Task.FromResult(new LoadedOrderContext($"loaded:{message.Term}"));
    }
}

/// <summary>
///     Handles a <see cref="LoadedSearchQuery" /> using the context loaded for the mediation.
/// </summary>
internal sealed class LoadedSearchHandler : IQueryHandler<LoadedSearchQuery, string>
{
    /// <summary>
    ///     The context the loader published for this mediation.
    /// </summary>
    private readonly IMessageContext<LoadedOrderContext> _context;

    /// <summary>
    ///     Initializes a new instance of the <see cref="LoadedSearchHandler" /> class.
    /// </summary>
    /// <param name="context">The context the loader published for this mediation.</param>
    public LoadedSearchHandler(IMessageContext<LoadedOrderContext> context)
    {
        _context = context;
    }

    /// <inheritdoc />
    public Task<string> HandleAsync(LoadedSearchQuery message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        return Task.FromResult(_context.Value.Value);
    }
}

/// <summary>
///     An event whose handler reads the context its loader loads.
/// </summary>
internal sealed class LoadedPlacedEvent : IEvent
{
    /// <summary>
    ///     Gets or sets a value indicating whether the main handler ran.
    /// </summary>
    public bool HandlerRan { get; set; }

    /// <summary>
    ///     Gets or sets the context value the handler observed through the loaded slot.
    /// </summary>
    public string? SeenContext { get; set; }
}

/// <summary>
///     Loads the context for a <see cref="LoadedPlacedEvent" />.
/// </summary>
internal sealed class LoadedPlacedLoader : IEventContextLoader<LoadedPlacedEvent, LoadedOrderContext>
{
    /// <inheritdoc />
    public Task<LoadedOrderContext> LoadAsync(LoadedPlacedEvent message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        return Task.FromResult(new LoadedOrderContext("loaded:event"));
    }
}

/// <summary>
///     Handles a <see cref="LoadedPlacedEvent" /> using the context loaded for the mediation.
/// </summary>
internal sealed class LoadedPlacedHandler : IEventHandler<LoadedPlacedEvent>
{
    /// <summary>
    ///     The context the loader published for this mediation.
    /// </summary>
    private readonly IMessageContext<LoadedOrderContext> _context;

    /// <summary>
    ///     Initializes a new instance of the <see cref="LoadedPlacedHandler" /> class.
    /// </summary>
    /// <param name="context">The context the loader published for this mediation.</param>
    public LoadedPlacedHandler(IMessageContext<LoadedOrderContext> context)
    {
        _context = context;
    }

    /// <inheritdoc />
    public Task HandleAsync(LoadedPlacedEvent message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        message.HandlerRan = true;
        message.SeenContext = _context.Value.Value;

        return Task.CompletedTask;
    }
}

/// <summary>
///     The fault the test loader throws and the test classifier recognizes.
/// </summary>
internal sealed class ContextLoadConflictException : Exception
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ContextLoadConflictException" /> class.
    /// </summary>
    /// <param name="message">The message describing the conflict.</param>
    public ContextLoadConflictException(string message)
        : base(message)
    {
    }
}

/// <summary>
///     Recognizes the loader conflict as a denial.
/// </summary>
internal sealed class ContextLoadConflictClassifier : IFaultRefusalClassifier
{
    /// <inheritdoc />
    public bool TryClassify(Exception exception, out Refusal refusal)
    {
        if (exception is ContextLoadConflictException)
        {
            refusal = Refusal.Denied("the loader hit a conflict", "CONTEXT_CONFLICT");
            return true;
        }

        refusal = default;
        return false;
    }
}

/// <summary>
///     A command holding one exclusive key whose loader throws on demand.
/// </summary>
internal sealed class ThrowingLoadedCommand : ICommand<string>
{
    /// <summary>
    ///     Gets or sets the key the command holds its pipeline hold on.
    /// </summary>
    public string Key { get; set; } = "throwing-order";

    /// <summary>
    ///     Gets or sets a value indicating whether the loader throws instead of loading.
    /// </summary>
    public bool ShouldThrow { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether the main handler ran.
    /// </summary>
    public bool HandlerRan { get; set; }
}

/// <summary>
///     Declares the exclusive hold of <see cref="ThrowingLoadedCommand" /> on its key.
/// </summary>
internal sealed class ThrowingLoadedHoldDefinition : IHoldDefinition<ThrowingLoadedCommand>
{
    /// <inheritdoc />
    public HoldDeclaration Hold => HoldDeclaration.Exclusive<ThrowingLoadedCommand>(command => command.Key);
}

/// <summary>
///     Throws the recognized conflict for a <see cref="ThrowingLoadedCommand" /> that asks for it, standing in for
///     a loader whose store reports a conflict.
/// </summary>
internal sealed class ThrowingLoadedLoader : ICommandContextLoader<ThrowingLoadedCommand, LoadedOrderContext>
{
    /// <inheritdoc />
    public Task<LoadedOrderContext> LoadAsync(ThrowingLoadedCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.ShouldThrow)
        {
            throw new ContextLoadConflictException("the loader hit a conflict");
        }

        return Task.FromResult(new LoadedOrderContext("loaded"));
    }
}

/// <summary>
///     Handles a <see cref="ThrowingLoadedCommand" /> using the context loaded for the mediation.
/// </summary>
internal sealed class ThrowingLoadedHandler : ICommandHandler<ThrowingLoadedCommand, string>
{
    /// <summary>
    ///     The context the loader published for this mediation.
    /// </summary>
    private readonly IMessageContext<LoadedOrderContext> _context;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ThrowingLoadedHandler" /> class.
    /// </summary>
    /// <param name="context">The context the loader published for this mediation.</param>
    public ThrowingLoadedHandler(IMessageContext<LoadedOrderContext> context)
    {
        _context = context;
    }

    /// <inheritdoc />
    public Task<string> HandleAsync(ThrowingLoadedCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        message.HandlerRan = true;

        return Task.FromResult(_context.Value.Value);
    }
}
