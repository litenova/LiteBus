using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Holds all well-known LiteBus and framework type symbols for one compilation, resolved once and read lock-free.
/// </summary>
/// <remarks>
///     Shared across all LiteBus analyzers for the lifetime of a <see cref="Compilation" /> through
///     <see cref="LiteBusCompilationCache" />. All collections built here are immutable after construction, so
///     concurrent analyzer actions read them with zero locking.
/// </remarks>
internal sealed class LiteBusKnownSymbols
{
    /// <summary>
    ///     Maps each resolved LiteBus handler open generic interface definition to its pipeline stage name.
    /// </summary>
    private readonly Dictionary<INamedTypeSymbol, string> _handlerPipelines;

    /// <summary>
    ///     The assemblies that declare any resolved LiteBus contract symbol in this compilation.
    /// </summary>
    private readonly HashSet<IAssemblySymbol> _liteBusSymbolAssemblies;

    /// <summary>
    ///     Initializes a new instance of the <see cref="LiteBusKnownSymbols" /> class.
    /// </summary>
    /// <param name="compilation">The compilation whose well-known symbols are resolved.</param>
    internal LiteBusKnownSymbols(Compilation compilation)
    {
        if (compilation is null)
        {
            throw new ArgumentNullException(nameof(compilation));
        }

        _handlerPipelines = new Dictionary<INamedTypeSymbol, string>(SymbolEqualityComparer.Default);
        _liteBusSymbolAssemblies = new HashSet<IAssemblySymbol>(SymbolEqualityComparer.Default);

        var distinctHandlerMetadataNames = new HashSet<string>(StringComparer.Ordinal);
        var hasCommand = false;
        var hasQuery = false;
        var hasEvent = false;

        foreach (var entry in HandlerAnalysis.HandlerInterfaceMap)
        {
            distinctHandlerMetadataNames.Add(entry.MetadataName);
            var resolved = compilation.GetTypeByMetadataName(entry.MetadataName);

            if (resolved is null)
            {
                continue;
            }

            _handlerPipelines[resolved] = entry.Pipeline;
            TrackLiteBusAssembly(resolved);

            if (entry.Pipeline.StartsWith("command", StringComparison.Ordinal))
            {
                hasCommand = true;
            }
            else if (entry.Pipeline.StartsWith("query", StringComparison.Ordinal) ||
                     entry.Pipeline.StartsWith("stream query", StringComparison.Ordinal))
            {
                hasQuery = true;
            }
            else if (entry.Pipeline.StartsWith("event", StringComparison.Ordinal))
            {
                hasEvent = true;
            }
        }

        HandlerInterfaceLookupCount = distinctHandlerMetadataNames.Count;
        HasAnyHandlerInterface = _handlerPipelines.Count > 0;
        HasCommandHandlerInterface = hasCommand;
        HasQueryHandlerInterface = hasQuery;
        HasEventHandlerInterface = hasEvent;
        HasCommandOrEventHandlerInterface = hasCommand || hasEvent;

        Declarations = new DeclarationSymbols(compilation);
        TrackDeclarationAssemblies(Declarations);

        ICommand = ResolveAndTrack(compilation, "LiteBus.Commands.Abstractions.ICommand");
        ICommandWithResult = ResolveAndTrack(compilation, "LiteBus.Commands.Abstractions.ICommand`1");
        IQuery = ResolveAndTrack(compilation, "LiteBus.Queries.Abstractions.IQuery");
        IQueryWithResult = ResolveAndTrack(compilation, "LiteBus.Queries.Abstractions.IQuery`1");
        IStreamQuery = ResolveAndTrack(compilation, "LiteBus.Queries.Abstractions.IStreamQuery`1");
        IEvent = ResolveAndTrack(compilation, "LiteBus.Events.Abstractions.IEvent");
        IProducesResult = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IProducesResult`1");
        IStreamMessage = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IStreamMessage`1");
        IReadOnlyMessage = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IReadOnlyMessage");

        ICommandHandler = ResolveAndTrack(compilation, "LiteBus.Commands.Abstractions.ICommandHandler`1");
        ICommandHandlerWithResult = ResolveAndTrack(compilation, "LiteBus.Commands.Abstractions.ICommandHandler`2");
        IQueryHandler = ResolveAndTrack(compilation, "LiteBus.Queries.Abstractions.IQueryHandler`2");
        IStreamQueryHandler = ResolveAndTrack(compilation, "LiteBus.Queries.Abstractions.IStreamQueryHandler`2");
        IEventHandler = ResolveAndTrack(compilation, "LiteBus.Events.Abstractions.IEventHandler`1");
        IAsyncMessageHandler = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IAsyncMessageHandler`1");
        IAsyncMessageHandlerWithResult = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IAsyncMessageHandler`2");
        IMessageHandlerWithResult = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IMessageHandler`2");
        IStreamMessageHandler = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IStreamMessageHandler`2");
        IMessagePreHandler = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IMessagePreHandler`1");
        IMessagePostHandler = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IMessagePostHandler`1");
        IMessagePostHandlerWithResult = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IMessagePostHandler`2");
        IMessageErrorHandler = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IMessageErrorHandler`1");
        IMessageErrorHandlerWithResult = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IMessageErrorHandler`2");
        IMessageCompletionHandler = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IMessageCompletionHandler`1");
        IMessageCompletionHandlerWithResult = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IMessageCompletionHandler`2");
        IMessageGuard = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IMessageGuard`1");
        IMessageValidator = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IMessageValidator`1");
        IMessageShortcutUntyped = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IMessageShortcut`1");
        IMessageShortcutTyped = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IMessageShortcut`2");
        IMessageRefusalMapper = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IMessageRefusalMapper`2");
        IMessageParser = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IMessageParser`2");
        ICommandParser = ResolveAndTrack(compilation, "LiteBus.Commands.Abstractions.ICommandParser`2");
        IQueryParser = ResolveAndTrack(compilation, "LiteBus.Queries.Abstractions.IQueryParser`2");
        IEventParser = ResolveAndTrack(compilation, "LiteBus.Events.Abstractions.IEventParser`2");
        IParsedMessage = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IParsedMessage`1");
        IMessageContextLoader = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IMessageContextLoader`2");
        ICommandContextLoader = ResolveAndTrack(compilation, "LiteBus.Commands.Abstractions.ICommandContextLoader`2");
        IQueryContextLoader = ResolveAndTrack(compilation, "LiteBus.Queries.Abstractions.IQueryContextLoader`2");
        IEventContextLoader = ResolveAndTrack(compilation, "LiteBus.Events.Abstractions.IEventContextLoader`2");
        IMessageContext = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IMessageContext`1");

        IdempotencyDeclaration = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IdempotencyDeclaration");
        KeyedIdempotencyDeclaration = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.KeyedIdempotencyDeclaration");
        IIdempotencyDefinition = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IIdempotencyDefinition`1");
        TenancyDeclaration = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.Tenancy.TenancyDeclaration");

        IContractWriter = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IContractWriter");
        IMessageContractRegistry = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IMessageContractRegistry");
        MessageContractBuilder = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.MessageContractBuilder");
        MessageContractAttribute = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.MessageContractAttribute");
        MessageContractsRegisteredInAttribute = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.MessageContractsRegisteredInAttribute");
        CommandModuleBuilder = ResolveAndTrack(compilation, "LiteBus.Commands.CommandModuleBuilder");
        EventModuleBuilder = ResolveAndTrack(compilation, "LiteBus.Events.EventModuleBuilder");
        QueryModuleBuilder = ResolveAndTrack(compilation, "LiteBus.Queries.QueryModuleBuilder");

        HandlerTagAttribute = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.HandlerTagAttribute");
        HandlerPriorityAttribute = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.HandlerPriorityAttribute");
        SubscriberNameAttribute = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.SubscriberNameAttribute");

        IInbox = ResolveAndTrack(compilation, "LiteBus.Inbox.Abstractions.IInbox");
        ITransactionalInbox = ResolveAndTrack(compilation, "LiteBus.Inbox.Abstractions.ITransactionalInbox");
        ITransactionalInboxGeneric = ResolveAndTrack(compilation, "LiteBus.Inbox.Abstractions.ITransactionalInbox`1");
        IInboxStore = ResolveAndTrack(compilation, "LiteBus.Inbox.Abstractions.IInboxStore");
        ITransactionalInboxStore = ResolveAndTrack(compilation, "LiteBus.Inbox.Abstractions.ITransactionalInboxStore");

        IOutbox = ResolveAndTrack(compilation, "LiteBus.Outbox.Abstractions.IOutbox");
        ITransactionalOutbox = ResolveAndTrack(compilation, "LiteBus.Outbox.Abstractions.ITransactionalOutbox");
        ITransactionalOutboxGeneric = ResolveAndTrack(compilation, "LiteBus.Outbox.Abstractions.ITransactionalOutbox`1");
        IOutboxStore = ResolveAndTrack(compilation, "LiteBus.Outbox.Abstractions.IOutboxStore");
        ITransactionalOutboxStore = ResolveAndTrack(compilation, "LiteBus.Outbox.Abstractions.ITransactionalOutboxStore");

        InboxModuleBuilder = ResolveAndTrack(compilation, "LiteBus.Inbox.Abstractions.InboxModuleBuilder");
        OutboxModuleBuilder = ResolveAndTrack(compilation, "LiteBus.Outbox.Abstractions.OutboxModuleBuilder");
        EfCoreInboxStorageModuleBuilder = ResolveAndTrack(compilation, "LiteBus.Inbox.Storage.EntityFrameworkCore.EfCoreInboxStorageModuleBuilder");
        EfCoreOutboxStorageModuleBuilder = ResolveAndTrack(compilation, "LiteBus.Outbox.Storage.EntityFrameworkCore.EfCoreOutboxStorageModuleBuilder");
        IDomainEventTranslator = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IDomainEventTranslator`1");

        ICommandMediator = ResolveAndTrack(compilation, "LiteBus.Commands.Abstractions.ICommandMediator");
        ICommandBatchMediator = ResolveAndTrack(compilation, "LiteBus.Commands.Abstractions.ICommandBatchMediator");
        IEventMediator = ResolveAndTrack(compilation, "LiteBus.Events.Abstractions.IEventMediator");
        IQueryMediator = ResolveAndTrack(compilation, "LiteBus.Queries.Abstractions.IQueryMediator");
        IMessageMediator = ResolveAndTrack(compilation, "LiteBus.Messaging.Abstractions.IMessageMediator");
        ITransportPublisher = ResolveAndTrack(compilation, "LiteBus.Transport.Abstractions.ITransportPublisher");

        QueryHandlerImpureDependencies = ResolveSet(compilation, LiteBusSymbols.QueryHandlerImpureDependencyMetadataNames);
        AllImpureDependencies = ResolveSet(compilation, LiteBusSymbols.ImpureDependencyMetadataNames);

        SystemAttribute = compilation.GetTypeByMetadataName("System.Attribute");
        SystemType = compilation.GetTypeByMetadataName("System.Type");
        SystemIServiceProvider = compilation.GetTypeByMetadataName("System.IServiceProvider");
        SystemReflectionAssembly = compilation.GetTypeByMetadataName("System.Reflection.Assembly");
        EfCoreDbContext = compilation.GetTypeByMetadataName("Microsoft.EntityFrameworkCore.DbContext");

        HasAnyDurableMarker = ICommand is not null || ICommandWithResult is not null || IEvent is not null;
    }

    /// <summary>
    ///     Gets the number of distinct handler interface metadata names resolved when building the handler map.
    /// </summary>
    internal int HandlerInterfaceLookupCount { get; }

    /// <summary>
    ///     Gets the lock-free lookup table from resolved handler open generic interfaces to pipeline stage names.
    /// </summary>
    internal IReadOnlyDictionary<INamedTypeSymbol, string> HandlerPipelines => _handlerPipelines;

    /// <summary>
    ///     Gets the set of assemblies declaring resolved LiteBus contract symbols in this compilation.
    /// </summary>
    internal IReadOnlyCollection<IAssemblySymbol> LiteBusSymbolAssemblies => _liteBusSymbolAssemblies;

    /// <summary>
    ///     Gets a value indicating whether any LiteBus handler interface resolved in the compilation.
    /// </summary>
    internal bool HasAnyHandlerInterface { get; }

    /// <summary>
    ///     Gets a value indicating whether any command handler interface resolved in the compilation.
    /// </summary>
    internal bool HasCommandHandlerInterface { get; }

    /// <summary>
    ///     Gets a value indicating whether any query or stream query handler interface resolved in the compilation.
    /// </summary>
    internal bool HasQueryHandlerInterface { get; }

    /// <summary>
    ///     Gets a value indicating whether any event handler interface resolved in the compilation.
    /// </summary>
    internal bool HasEventHandlerInterface { get; }

    /// <summary>
    ///     Gets a value indicating whether any command or event handler interface resolved in the compilation.
    /// </summary>
    internal bool HasCommandOrEventHandlerInterface { get; }

    /// <summary>
    ///     Gets a value indicating whether any durable message marker interface resolved in the compilation.
    /// </summary>
    internal bool HasAnyDurableMarker { get; }

    /// <summary>
    ///     Gets the shared declaration symbol table for this compilation.
    /// </summary>
    internal DeclarationSymbols Declarations { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Commands.Abstractions.ICommand</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? ICommand { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Commands.Abstractions.ICommand&lt;TResult&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? ICommandWithResult { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Queries.Abstractions.IQuery</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IQuery { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Queries.Abstractions.IQuery&lt;TResult&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IQueryWithResult { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Queries.Abstractions.IStreamQuery&lt;TResult&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IStreamQuery { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Events.Abstractions.IEvent</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IEvent { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IProducesResult&lt;TMessageResult&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IProducesResult { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IStreamMessage&lt;TMessageResult&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IStreamMessage { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IReadOnlyMessage</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IReadOnlyMessage { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Commands.Abstractions.ICommandHandler&lt;TCommand&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? ICommandHandler { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Commands.Abstractions.ICommandHandler&lt;TCommand, TCommandResult&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? ICommandHandlerWithResult { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Queries.Abstractions.IQueryHandler&lt;TQuery, TQueryResult&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IQueryHandler { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Queries.Abstractions.IStreamQueryHandler&lt;TQuery, TQueryResult&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IStreamQueryHandler { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Events.Abstractions.IEventHandler&lt;TEvent&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IEventHandler { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IAsyncMessageHandler&lt;TMessage&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IAsyncMessageHandler { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IAsyncMessageHandler&lt;TMessage, TMessageResult&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IAsyncMessageHandlerWithResult { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IMessageHandler&lt;TMessage, TMessageResult&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IMessageHandlerWithResult { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IStreamMessageHandler&lt;TMessage, TMessageResult&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IStreamMessageHandler { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IMessagePreHandler&lt;TMessage&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IMessagePreHandler { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IMessagePostHandler&lt;TMessage&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IMessagePostHandler { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IMessagePostHandler&lt;TMessage, TResult&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IMessagePostHandlerWithResult { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IMessageErrorHandler&lt;TMessage&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IMessageErrorHandler { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IMessageErrorHandler&lt;TMessage, TResult&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IMessageErrorHandlerWithResult { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IMessageCompletionHandler&lt;TMessage&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IMessageCompletionHandler { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IMessageCompletionHandler&lt;TMessage, TResult&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IMessageCompletionHandlerWithResult { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IMessageGuard&lt;TMessage&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IMessageGuard { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IMessageValidator&lt;TMessage&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IMessageValidator { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IMessageShortcut&lt;TMessage&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IMessageShortcutUntyped { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IMessageShortcut&lt;TMessage, TMessageResult&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IMessageShortcutTyped { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IMessageRefusalMapper&lt;TMessage, TResult&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IMessageRefusalMapper { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IMessageParser&lt;TMessage, TParsed&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IMessageParser { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Commands.Abstractions.ICommandParser&lt;TCommand, TParsed&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? ICommandParser { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Queries.Abstractions.IQueryParser&lt;TQuery, TParsed&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IQueryParser { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Events.Abstractions.IEventParser&lt;TEvent, TParsed&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IEventParser { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IParsedMessage&lt;TParsed&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IParsedMessage { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IMessageContextLoader&lt;TMessage, TContext&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IMessageContextLoader { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Commands.Abstractions.ICommandContextLoader&lt;TCommand, TContext&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? ICommandContextLoader { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Queries.Abstractions.IQueryContextLoader&lt;TQuery, TContext&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IQueryContextLoader { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Events.Abstractions.IEventContextLoader&lt;TEvent, TContext&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IEventContextLoader { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IMessageContext&lt;TContext&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IMessageContext { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IdempotencyDeclaration</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IdempotencyDeclaration { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.KeyedIdempotencyDeclaration</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? KeyedIdempotencyDeclaration { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IIdempotencyDefinition&lt;TMessage&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IIdempotencyDefinition { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.Tenancy.TenancyDeclaration</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? TenancyDeclaration { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IContractWriter</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IContractWriter { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IMessageContractRegistry</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IMessageContractRegistry { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.MessageContractBuilder</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? MessageContractBuilder { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.MessageContractAttribute</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? MessageContractAttribute { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.MessageContractsRegisteredInAttribute</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? MessageContractsRegisteredInAttribute { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Commands.CommandModuleBuilder</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? CommandModuleBuilder { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Events.EventModuleBuilder</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? EventModuleBuilder { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Queries.QueryModuleBuilder</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? QueryModuleBuilder { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.HandlerTagAttribute</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? HandlerTagAttribute { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.HandlerPriorityAttribute</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? HandlerPriorityAttribute { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.SubscriberNameAttribute</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? SubscriberNameAttribute { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Inbox.Abstractions.IInbox</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IInbox { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Inbox.Abstractions.ITransactionalInbox</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? ITransactionalInbox { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Inbox.Abstractions.ITransactionalInbox&lt;TContext&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? ITransactionalInboxGeneric { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Inbox.Abstractions.IInboxStore</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IInboxStore { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Inbox.Abstractions.ITransactionalInboxStore</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? ITransactionalInboxStore { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Outbox.Abstractions.IOutbox</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IOutbox { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Outbox.Abstractions.ITransactionalOutbox</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? ITransactionalOutbox { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Outbox.Abstractions.ITransactionalOutbox&lt;TContext&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? ITransactionalOutboxGeneric { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Outbox.Abstractions.IOutboxStore</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IOutboxStore { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Outbox.Abstractions.ITransactionalOutboxStore</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? ITransactionalOutboxStore { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Inbox.Abstractions.InboxModuleBuilder</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? InboxModuleBuilder { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Outbox.Abstractions.OutboxModuleBuilder</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? OutboxModuleBuilder { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Inbox.Storage.EntityFrameworkCore.EfCoreInboxStorageModuleBuilder</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? EfCoreInboxStorageModuleBuilder { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Outbox.Storage.EntityFrameworkCore.EfCoreOutboxStorageModuleBuilder</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? EfCoreOutboxStorageModuleBuilder { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IDomainEventTranslator&lt;TDomainEvent&gt;</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IDomainEventTranslator { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Commands.Abstractions.ICommandMediator</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? ICommandMediator { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Commands.Abstractions.ICommandBatchMediator</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? ICommandBatchMediator { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Events.Abstractions.IEventMediator</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IEventMediator { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Queries.Abstractions.IQueryMediator</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IQueryMediator { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Messaging.Abstractions.IMessageMediator</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? IMessageMediator { get; }

    /// <summary>
    ///     Gets <c>LiteBus.Transport.Abstractions.ITransportPublisher</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? ITransportPublisher { get; }

    /// <summary>
    ///     Gets the resolved impure dependency symbols forbidden in query handlers by LB1003.
    /// </summary>
    internal ImmutableHashSet<INamedTypeSymbol> QueryHandlerImpureDependencies { get; }

    /// <summary>
    ///     Gets the resolved impure dependency symbols including <c>IQueryMediator</c>.
    /// </summary>
    internal ImmutableHashSet<INamedTypeSymbol> AllImpureDependencies { get; }

    /// <summary>
    ///     Gets <c>System.Attribute</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? SystemAttribute { get; }

    /// <summary>
    ///     Gets <c>System.Type</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? SystemType { get; }

    /// <summary>
    ///     Gets <c>System.IServiceProvider</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? SystemIServiceProvider { get; }

    /// <summary>
    ///     Gets <c>System.Reflection.Assembly</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? SystemReflectionAssembly { get; }

    /// <summary>
    ///     Gets <c>Microsoft.EntityFrameworkCore.DbContext</c>, when referenced.
    /// </summary>
    internal INamedTypeSymbol? EfCoreDbContext { get; }

    /// <summary>
    ///     Resolves the pipeline stage name for an implemented handler interface in <c>O(1)</c> without locking.
    /// </summary>
    /// <param name="handlerInterface">The implemented interface symbol.</param>
    /// <returns>The pipeline stage name, or <see langword="null" /> when the interface is not a LiteBus handler contract.</returns>
    internal string? TryGetHandlerPipeline(INamedTypeSymbol handlerInterface)
    {
        if (!handlerInterface.IsGenericType)
        {
            return null;
        }

        return _handlerPipelines.TryGetValue(handlerInterface.OriginalDefinition, out var pipeline)
            ? pipeline
            : null;
    }

    /// <summary>
    ///     Determines whether any handler interface for the supplied pipeline stage resolved in this compilation.
    /// </summary>
    /// <param name="pipeline">The pipeline stage name.</param>
    /// <returns><see langword="true" /> when at least one interface for the pipeline resolved; otherwise, <see langword="false" />.</returns>
    internal bool HasPipelineInterface(string pipeline)
    {
        foreach (var entry in _handlerPipelines.Values)
        {
            if (string.Equals(entry, pipeline, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether the type implements any durable command or event marker interface.
    /// </summary>
    /// <param name="messageType">The candidate message type symbol.</param>
    /// <returns><see langword="true" /> when the type implements a durable marker; otherwise, <see langword="false" />.</returns>
    internal bool IsDurableMessageType(ITypeSymbol messageType)
    {
        if (!HasAnyDurableMarker)
        {
            return false;
        }

        foreach (var candidate in messageType.AllInterfaces)
        {
            var original = candidate.OriginalDefinition;

            if (ICommand is not null && SymbolEqualityComparer.Default.Equals(original, ICommand))
            {
                return true;
            }

            if (ICommandWithResult is not null && SymbolEqualityComparer.Default.Equals(original, ICommandWithResult))
            {
                return true;
            }

            if (IEvent is not null && SymbolEqualityComparer.Default.Equals(original, IEvent))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether a type derives from <c>System.Attribute</c>.
    /// </summary>
    /// <param name="type">The candidate type symbol.</param>
    /// <returns><see langword="true" /> when <paramref name="type" /> is a class deriving from <c>System.Attribute</c>; otherwise, <see langword="false" />.</returns>
    internal bool DerivesFromSystemAttribute(INamedTypeSymbol type)
    {
        if (type.TypeKind != TypeKind.Class || SystemAttribute is null)
        {
            return false;
        }

        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, SystemAttribute))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Resolves one metadata name and tracks its containing assembly as a LiteBus root assembly.
    /// </summary>
    /// <param name="compilation">The compilation to query.</param>
    /// <param name="metadataName">The fully qualified metadata name.</param>
    /// <returns>The resolved symbol, or <see langword="null" /> when absent.</returns>
    private INamedTypeSymbol? ResolveAndTrack(Compilation compilation, string metadataName)
    {
        var symbol = compilation.GetTypeByMetadataName(metadataName);

        if (symbol is not null)
        {
            TrackLiteBusAssembly(symbol);
        }

        return symbol;
    }

    /// <summary>
    ///     Resolves a set of metadata names into an immutable symbol hash set.
    /// </summary>
    /// <param name="compilation">The compilation to query.</param>
    /// <param name="metadataNames">The metadata names to resolve.</param>
    /// <returns>The resolved symbols.</returns>
    private ImmutableHashSet<INamedTypeSymbol> ResolveSet(Compilation compilation, ImmutableArray<string> metadataNames)
    {
        var builder = ImmutableHashSet.CreateBuilder<INamedTypeSymbol>(SymbolEqualityComparer.Default);

        foreach (var metadataName in metadataNames)
        {
            var symbol = ResolveAndTrack(compilation, metadataName);

            if (symbol is not null)
            {
                builder.Add(symbol);
            }
        }

        return builder.ToImmutable();
    }

    /// <summary>
    ///     Records the containing assembly of a resolved LiteBus symbol.
    /// </summary>
    /// <param name="symbol">The resolved symbol.</param>
    private void TrackLiteBusAssembly(INamedTypeSymbol? symbol)
    {
        if (symbol?.ContainingAssembly is { } assembly)
        {
            _liteBusSymbolAssemblies.Add(assembly);
        }
    }

    /// <summary>
    ///     Records the containing assemblies of all resolved declaration symbols.
    /// </summary>
    /// <param name="declarations">The declaration symbols table.</param>
    private void TrackDeclarationAssemblies(DeclarationSymbols declarations)
    {
        foreach (var marker in declarations.CommandMarkers)
        {
            TrackLiteBusAssembly(marker);
        }

        foreach (var marker in declarations.QueryMarkers)
        {
            TrackLiteBusAssembly(marker);
        }

        foreach (var marker in declarations.StreamQueryMarkers)
        {
            TrackLiteBusAssembly(marker);
        }

        TrackLiteBusAssembly(declarations.DefinitionContract);
        TrackLiteBusAssembly(declarations.DescribingContract);
        TrackLiteBusAssembly(declarations.Declarations);
        TrackLiteBusAssembly(declarations.CatalogSourceContract);
        TrackLiteBusAssembly(declarations.DeclarationCatalog);
        TrackLiteBusAssembly(declarations.AuditDeclaration);
        TrackLiteBusAssembly(declarations.AuthorizationDeclaration);
        TrackLiteBusAssembly(declarations.MessageDeclarationAnnotation);
        TrackLiteBusAssembly(declarations.DeclarationExempt);
    }
}
