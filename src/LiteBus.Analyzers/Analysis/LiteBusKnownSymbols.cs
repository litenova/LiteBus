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
    private readonly Dictionary<INamedTypeSymbol, string> _handlerPipelines;

    private readonly HashSet<IAssemblySymbol> _liteBusSymbolAssemblies;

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

    internal int HandlerInterfaceLookupCount { get; }

    internal IReadOnlyDictionary<INamedTypeSymbol, string> HandlerPipelines => _handlerPipelines;

    internal IReadOnlyCollection<IAssemblySymbol> LiteBusSymbolAssemblies => _liteBusSymbolAssemblies;

    internal bool HasAnyHandlerInterface { get; }

    internal bool HasCommandHandlerInterface { get; }

    internal bool HasQueryHandlerInterface { get; }

    internal bool HasEventHandlerInterface { get; }

    internal bool HasCommandOrEventHandlerInterface { get; }

    internal bool HasAnyDurableMarker { get; }

    internal DeclarationSymbols Declarations { get; }

    internal INamedTypeSymbol? ICommand { get; }

    internal INamedTypeSymbol? ICommandWithResult { get; }

    internal INamedTypeSymbol? IQuery { get; }

    internal INamedTypeSymbol? IQueryWithResult { get; }

    internal INamedTypeSymbol? IStreamQuery { get; }

    internal INamedTypeSymbol? IEvent { get; }

    internal INamedTypeSymbol? IProducesResult { get; }

    internal INamedTypeSymbol? IStreamMessage { get; }

    internal INamedTypeSymbol? IReadOnlyMessage { get; }

    internal INamedTypeSymbol? ICommandHandler { get; }

    internal INamedTypeSymbol? ICommandHandlerWithResult { get; }

    internal INamedTypeSymbol? IQueryHandler { get; }

    internal INamedTypeSymbol? IStreamQueryHandler { get; }

    internal INamedTypeSymbol? IEventHandler { get; }

    internal INamedTypeSymbol? IAsyncMessageHandler { get; }

    internal INamedTypeSymbol? IAsyncMessageHandlerWithResult { get; }

    internal INamedTypeSymbol? IMessageHandlerWithResult { get; }

    internal INamedTypeSymbol? IStreamMessageHandler { get; }

    internal INamedTypeSymbol? IMessagePreHandler { get; }

    internal INamedTypeSymbol? IMessagePostHandler { get; }

    internal INamedTypeSymbol? IMessagePostHandlerWithResult { get; }

    internal INamedTypeSymbol? IMessageErrorHandler { get; }

    internal INamedTypeSymbol? IMessageErrorHandlerWithResult { get; }

    internal INamedTypeSymbol? IMessageCompletionHandler { get; }

    internal INamedTypeSymbol? IMessageCompletionHandlerWithResult { get; }

    internal INamedTypeSymbol? IMessageGuard { get; }

    internal INamedTypeSymbol? IMessageValidator { get; }

    internal INamedTypeSymbol? IMessageShortcutUntyped { get; }

    internal INamedTypeSymbol? IMessageShortcutTyped { get; }

    internal INamedTypeSymbol? IMessageRefusalMapper { get; }

    internal INamedTypeSymbol? IMessageParser { get; }

    internal INamedTypeSymbol? ICommandParser { get; }

    internal INamedTypeSymbol? IQueryParser { get; }

    internal INamedTypeSymbol? IEventParser { get; }

    internal INamedTypeSymbol? IParsedMessage { get; }

    internal INamedTypeSymbol? IMessageContextLoader { get; }

    internal INamedTypeSymbol? ICommandContextLoader { get; }

    internal INamedTypeSymbol? IQueryContextLoader { get; }

    internal INamedTypeSymbol? IEventContextLoader { get; }

    internal INamedTypeSymbol? IMessageContext { get; }

    internal INamedTypeSymbol? IdempotencyDeclaration { get; }

    internal INamedTypeSymbol? KeyedIdempotencyDeclaration { get; }

    internal INamedTypeSymbol? IIdempotencyDefinition { get; }

    internal INamedTypeSymbol? TenancyDeclaration { get; }

    internal INamedTypeSymbol? IContractWriter { get; }

    internal INamedTypeSymbol? IMessageContractRegistry { get; }

    internal INamedTypeSymbol? MessageContractBuilder { get; }

    internal INamedTypeSymbol? MessageContractAttribute { get; }

    internal INamedTypeSymbol? MessageContractsRegisteredInAttribute { get; }

    internal INamedTypeSymbol? CommandModuleBuilder { get; }

    internal INamedTypeSymbol? EventModuleBuilder { get; }

    internal INamedTypeSymbol? QueryModuleBuilder { get; }

    internal INamedTypeSymbol? HandlerTagAttribute { get; }

    internal INamedTypeSymbol? HandlerPriorityAttribute { get; }

    internal INamedTypeSymbol? SubscriberNameAttribute { get; }

    internal INamedTypeSymbol? IInbox { get; }

    internal INamedTypeSymbol? ITransactionalInbox { get; }

    internal INamedTypeSymbol? ITransactionalInboxGeneric { get; }

    internal INamedTypeSymbol? IInboxStore { get; }

    internal INamedTypeSymbol? ITransactionalInboxStore { get; }

    internal INamedTypeSymbol? IOutbox { get; }

    internal INamedTypeSymbol? ITransactionalOutbox { get; }

    internal INamedTypeSymbol? ITransactionalOutboxGeneric { get; }

    internal INamedTypeSymbol? IOutboxStore { get; }

    internal INamedTypeSymbol? ITransactionalOutboxStore { get; }

    internal INamedTypeSymbol? InboxModuleBuilder { get; }

    internal INamedTypeSymbol? OutboxModuleBuilder { get; }

    internal INamedTypeSymbol? EfCoreInboxStorageModuleBuilder { get; }

    internal INamedTypeSymbol? EfCoreOutboxStorageModuleBuilder { get; }

    internal INamedTypeSymbol? IDomainEventTranslator { get; }

    internal INamedTypeSymbol? ICommandMediator { get; }

    internal INamedTypeSymbol? ICommandBatchMediator { get; }

    internal INamedTypeSymbol? IEventMediator { get; }

    internal INamedTypeSymbol? IQueryMediator { get; }

    internal INamedTypeSymbol? IMessageMediator { get; }

    internal INamedTypeSymbol? ITransportPublisher { get; }

    internal ImmutableHashSet<INamedTypeSymbol> QueryHandlerImpureDependencies { get; }

    internal ImmutableHashSet<INamedTypeSymbol> AllImpureDependencies { get; }

    internal INamedTypeSymbol? SystemAttribute { get; }

    internal INamedTypeSymbol? SystemType { get; }

    internal INamedTypeSymbol? SystemIServiceProvider { get; }

    internal INamedTypeSymbol? SystemReflectionAssembly { get; }

    internal INamedTypeSymbol? EfCoreDbContext { get; }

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

    private INamedTypeSymbol? ResolveAndTrack(Compilation compilation, string metadataName)
    {
        var symbol = compilation.GetTypeByMetadataName(metadataName);

        if (symbol is not null)
        {
            TrackLiteBusAssembly(symbol);
        }

        return symbol;
    }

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

    private void TrackLiteBusAssembly(INamedTypeSymbol? symbol)
    {
        if (symbol?.ContainingAssembly is { } assembly)
        {
            _liteBusSymbolAssemblies.Add(assembly);
        }
    }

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
