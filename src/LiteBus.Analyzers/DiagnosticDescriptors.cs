using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers;

/// <summary>
///     Shared diagnostic descriptors for LiteBus analyzer rules.
/// </summary>
public static class DiagnosticDescriptors
{
    /// <summary>
    ///     Two command handlers are registered for the same command type.
    /// </summary>
    internal static readonly DiagnosticDescriptor DuplicateCommandHandler = new(
        DiagnosticIds.DuplicateCommandHandler,
        "Duplicate command handler",
        "Command type '{0}' has more than one command handler ('{1}' and '{2}'). Each command type must have exactly one handler.",
        "LiteBus.Handlers",
        DiagnosticSeverity.Error,
        true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>
    ///     A query handler depends on a side-effecting mediator or durable writer.
    /// </summary>
    internal static readonly DiagnosticDescriptor QueryHandlerImpurity = new(
        DiagnosticIds.QueryHandlerImpurity,
        "Query handler impurity",
        "Query handler '{0}' depends on '{1}'. Query handlers should be side-effect free and must not use command, event, inbox, outbox, or transport publisher APIs.",
        "LiteBus.Handlers",
        DiagnosticSeverity.Warning,
        true);

    /// <summary>
    ///     A command with a result type is stored through the inbox API.
    /// </summary>
    internal static readonly DiagnosticDescriptor CommandWithResultScheduledToInbox = new(
        DiagnosticIds.CommandWithResultScheduledToInbox,
        "Command with result scheduled to inbox",
        "Type '{0}' implements ICommand<{1}> and cannot be stored through IInbox.AcceptAsync or AcceptBatchAsync. Use a void command for inbox storage or send the command immediately through ICommandMediator.",
        "LiteBus.Inbox",
        DiagnosticSeverity.Error,
        true);

    /// <summary>
    ///     An open generic handler type has an unsupported generic arity.
    /// </summary>
    internal static readonly DiagnosticDescriptor UnsupportedOpenGenericHandler = new(
        DiagnosticIds.UnsupportedOpenGenericHandler,
        "Unsupported open generic handler",
        "Open generic handler '{0}' exposes {1} type parameters. LiteBus closes one, binding the handled message type, or two, binding the message type and the result type the message declares.",
        "LiteBus.Handlers",
        DiagnosticSeverity.Error,
        true);

    /// <summary>
    ///     A handled message type lacks a durable contract registration.
    /// </summary>
    internal static readonly DiagnosticDescriptor MissingMessageContractRegistration = new(
        DiagnosticIds.MissingMessageContractRegistration,
        "Missing message contract registration",
        "Message type '{0}' is handled by '{1}' but has no durable contract registration. Apply [MessageContract(\"name\", version)] or call Contracts.Register<{2}>(...) during module configuration.",
        "LiteBus.Contracts",
        DiagnosticSeverity.Warning,
        true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>
    ///     A command type has no main command handler in the compilation.
    /// </summary>
    internal static readonly DiagnosticDescriptor MissingCommandHandler = new(
        DiagnosticIds.MissingCommandHandler,
        "Missing command handler",
        "Command type '{0}' has no command handler. Register ICommandHandler<{0}> or a handler for a base command type that covers it.",
        "LiteBus.Handlers",
        DiagnosticSeverity.Error,
        true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>
    ///     A query type has no main query handler in the compilation.
    /// </summary>
    internal static readonly DiagnosticDescriptor MissingQueryHandler = new(
        DiagnosticIds.MissingQueryHandler,
        "Missing query handler",
        "Query type '{0}' has no query handler. Register IQueryHandler<{0}, TResult> or a handler for a base query type that covers it.",
        "LiteBus.Handlers",
        DiagnosticSeverity.Error,
        true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>
    ///     Two query handlers are registered for the same query type.
    /// </summary>
    internal static readonly DiagnosticDescriptor DuplicateQueryHandler = new(
        DiagnosticIds.DuplicateQueryHandler,
        "Duplicate query handler",
        "Query type '{0}' has more than one query handler ('{1}' and '{2}'). Each query type must have exactly one handler.",
        "LiteBus.Handlers",
        DiagnosticSeverity.Error,
        true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>
    ///     A handler tag is not referenced by any command or event mediation filter in the compilation.
    /// </summary>
    internal static readonly DiagnosticDescriptor OrphanHandlerTag = new(
        DiagnosticIds.OrphanHandlerTag,
        "Orphan handler tag",
        "Handler '{0}' is tagged with '{1}', but no command, query, or event mediation filter references that tag in this compilation",
        "LiteBus.Handlers",
        DiagnosticSeverity.Warning,
        true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>
    ///     The same handler type name appears in multiple assemblies and may be registered twice.
    /// </summary>
    internal static readonly DiagnosticDescriptor DuplicateHandlerAcrossAssemblies = new(
        DiagnosticIds.DuplicateHandlerAcrossAssemblies,
        "Duplicate handler across assemblies",
        "Handler name '{0}' is declared in assemblies '{1}' and '{2}'. RegisterFromAssembly may register both handlers for the same message type.",
        "LiteBus.Handlers",
        DiagnosticSeverity.Warning,
        true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>
    ///     A type depends on transactional outbox storage without a database context in the same constructor.
    /// </summary>
    internal static readonly DiagnosticDescriptor TransactionalOutboxWithoutDbContext = new(
        DiagnosticIds.TransactionalOutboxWithoutDbContext,
        "Transactional outbox without DbContext",
        "Type '{0}' injects ITransactionalOutboxStore but does not inject a DbContext in the same constructor. Transactional outbox requires an active EF Core unit of work.",
        "LiteBus.Outbox",
        DiagnosticSeverity.Warning,
        true);

    /// <summary>
    ///     An inbox or outbox processor is enabled without a dispatcher registration.
    /// </summary>
    internal static readonly DiagnosticDescriptor ProcessorEnabledWithoutDispatcher = new(
        DiagnosticIds.ProcessorEnabledWithoutDispatcher,
        "Processor enabled without dispatcher",
        "{0} enables the background processor but does not register a dispatcher in the same configuration scope. Call {2}, a broker-specific Use*Dispatch extension, or RegisterDispatcher before Enable{1}Processor.",
        "LiteBus.Configuration",
        DiagnosticSeverity.Error,
        true);

    /// <summary>
    ///     Transactional EF storage setup omits the save-changes interceptor.
    /// </summary>
    internal static readonly DiagnosticDescriptor TransactionalStorageWithoutInterceptor = new(
        DiagnosticIds.TransactionalStorageWithoutInterceptor,
        "Transactional storage without interceptor",
        "{0} calls EnforceTransactionalSetup() without EnableSaveChangesInterceptor() in the same configuration scope. Transactional inbox and outbox require the EF Core save-changes interceptor.",
        "LiteBus.Configuration",
        DiagnosticSeverity.Warning,
        true);

    /// <summary>
    ///     A type depends on transactional inbox storage without a database context in the same constructor.
    /// </summary>
    internal static readonly DiagnosticDescriptor TransactionalInboxWithoutDbContext = new(
        DiagnosticIds.TransactionalInboxWithoutDbContext,
        "Transactional inbox without DbContext",
        "Type '{0}' injects ITransactionalInboxStore but does not inject a DbContext in the same constructor. Transactional inbox requires an active EF Core unit of work.",
        "LiteBus.Inbox",
        DiagnosticSeverity.Warning,
        true);

    /// <summary>
    ///     A message type declares <c>[MessageContract]</c> but lacks explicit contract registration.
    /// </summary>
    internal static readonly DiagnosticDescriptor ExplicitMessageContractRegistration = new(
        DiagnosticIds.ExplicitMessageContractRegistration,
        "Explicit message contract registration recommended",
        "Message type '{0}' declares [MessageContract] but has no explicit Contracts.Register<{0}> or RegisterFromAssembly configuration. Runtime on-demand resolution still works; register explicitly for predictable contract discovery.",
        "LiteBus.Contracts",
        DiagnosticSeverity.Warning,
        true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>
    ///     A command or query type states no audit position.
    /// </summary>
    /// <remarks>
    ///     Disabled by default. Enable with <c>dotnet_diagnostic.LB1018.severity = warning</c> once the codebase has
    ///     declared its position, since turning it on silently would break every existing compilation.
    /// </remarks>
    internal static readonly DiagnosticDescriptor MissingAuditDeclaration = new(
        DiagnosticIds.MissingAuditDeclaration,
        "Message states no audit position",
        "Message type '{0}' declares neither [Audited] nor [AuditExempt] and has no IAuditDefinition. State the position explicitly so that an unaudited message is a recorded decision rather than an oversight.",
        "LiteBus.Auditing",
        DiagnosticSeverity.Warning,
        false,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>
    ///     A message states no position on a metadata value type the project requires it to declare.
    /// </summary>
    internal static readonly DiagnosticDescriptor MissingDeclaration = new(
        DiagnosticIds.MissingDeclaration,
        "Message states no position on a required declaration",
        "Message type '{0}' declares no '{1}'. Declare it with a definition class or an attribute annotated [MessageDeclaration(typeof({1}))], or record why it does not need one with [DeclarationExempt(typeof({1}), \"rationale\")].",
        "LiteBus.Declarations",
        DiagnosticSeverity.Warning,
        false,
        description: "Configure the required value types with litebus_required_declarations in .editorconfig, then enable this rule. It turns a written policy such as \"every command states the permission it requires\" into a build failure.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>
    ///     A required declaration type named in configuration cannot be resolved in the compilation.
    /// </summary>
    internal static readonly DiagnosticDescriptor UnresolvedRequiredDeclaration = new(
        DiagnosticIds.UnresolvedRequiredDeclaration,
        "Required declaration type not found",
        "litebus_required_declarations names '{0}', which does not resolve in this compilation. Use the full metadata name and make sure the project references the assembly declaring it.",
        "LiteBus.Declarations",
        DiagnosticSeverity.Warning,
        true,
        description: "In a project that references the LiteBus message contracts, a name that does not resolve is reported rather than skipped, because skipping it would silently disable the requirement it configures.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>
    ///     A shortcut uses the untyped shortcut contract for a message that produces a result.
    /// </summary>
    internal static readonly DiagnosticDescriptor UntypedShortcutOnResultMessage = new(
        DiagnosticIds.UntypedShortcutOnResultMessage,
        "Untyped shortcut on a message that produces a result",
        "Shortcut '{0}' implements the untyped shortcut contract for '{1}', which produces '{2}'. The untyped answer cannot carry a result, so answering fails at runtime with LiteBusConfigurationException. Implement {3}<{1}, {2}> instead.",
        "LiteBus.Handlers",
        DiagnosticSeverity.Warning,
        true);

    /// <summary>
    ///     A handler priority falls inside the range LiteBus reserves for the handlers it ships.
    /// </summary>
    internal static readonly DiagnosticDescriptor ReservedHandlerPriority = new(
        DiagnosticIds.ReservedHandlerPriority,
        "Handler priority is inside the range reserved by LiteBus",
        "Handler '{0}' has priority {1}, which is inside the range LiteBus reserves for its own handlers "
        + "(HandlerPriorities.ReservedFloor to ReservedCeiling). It is ordered against LiteBus stages such as the "
        + "persistence and audit writers rather than against other application handlers, and the position can move "
        + "between releases. Use a value below HandlerPriorities.ReservedFloor to run before every LiteBus handler, "
        + "or at or above HandlerPriorities.ReservedCeiling to run after them.",
        "LiteBus.Handlers",
        DiagnosticSeverity.Warning,
        true);

    /// <summary>
    ///     A command handler sends or publishes another message through a mediator inside its handle method.
    /// </summary>
    /// <remarks>
    ///     Set <c>litebus_forbid_nested_commands = true</c> in <c>.editorconfig</c> to report this rule at warning.
    ///     Without the option the rule reports nothing.
    /// </remarks>
    internal static readonly DiagnosticDescriptor NestedMediationInCommandHandler = new(
        DiagnosticIds.NestedMediationInCommandHandler,
        "Nested mediation in command handler",
        "Command handler '{0}' calls '{1}' inside its handle method. Mediating another message nests a second unit of work inside the first; stage follow-up work through the domain event collector or the transactional outbox instead.",
        "LiteBus.Handlers",
        DiagnosticSeverity.Warning,
        true,
        description: "Reads through IQueryMediator are not reported: queries are side-effect free by contract, so nesting a read nests no unit of work. EvaluateAsync guard checks are not reported either, because they decide without acting. The runtime counterpart is CommandModuleBuilder.ForbidNestedCommands(), which throws NestedMediationException before the inner pipeline starts. Set litebus_forbid_nested_commands = true in .editorconfig to report this rule at warning; without the option it reports nothing. An analyzer cannot see a ForbidNestedCommands() call made in another compilation, so the option pairs the build check with the runtime guarantee.");

    /// <summary>
    ///     A command handler injects an external side-effect type through its constructor.
    /// </summary>
    /// <remarks>
    ///     Disabled by default. Enable with <c>dotnet_diagnostic.LB1024.severity = warning</c> once the codebase is
    ///     ready to keep outside-world calls out of command handlers.
    /// </remarks>
    internal static readonly DiagnosticDescriptor ExternalSideEffectInCommandHandler = new(
        DiagnosticIds.ExternalSideEffectInCommandHandler,
        "External side effect in command handler",
        "Command handler '{0}' injects '{1}' through its constructor. Acting on the outside world before the commit leaves effects the unit of work cannot roll back; move the call behind the outbox or a completion handler.",
        "LiteBus.Handlers",
        DiagnosticSeverity.Warning,
        false,
        description: "The default forbidden types are System.Net.Http.HttpClient and System.Net.Http.IHttpClientFactory. Set litebus.LB1024.forbidden_types in .editorconfig to a comma-separated list of metadata names to replace them.");

    /// <summary>
    ///     Reports a command handler that injects <c>IOutbox</c> in a compilation that configures the transactional
    ///     outbox, where the enqueue commits in its own transaction instead of with the domain write.
    /// </summary>
    internal static readonly DiagnosticDescriptor NonTransactionalOutboxInCommandHandler = new(
        DiagnosticIds.NonTransactionalOutboxInCommandHandler,
        "Non-transactional outbox in command handler",
        "Command handler '{0}' injects IOutbox, which commits the outbox row in its own transaction. Inject {1} so the row commits with the domain write.",
        "LiteBus.Outbox",
        DiagnosticSeverity.Warning,
        true,
        description: "Inside a unit of work, IOutbox.EnqueueAsync writes and commits the envelope at once, so a later rollback of the domain write still leaves a published event. ITransactionalOutbox<TContext> stages the envelope in the same DbContext transaction when the Entity Framework Core outbox storage resolves; ITransactionalOutbox stages it in the ambient session when the Marten or PostgreSQL outbox storage resolves.");

    /// <summary>
    ///     Reports a transactional outbox injected for a context that no outbox storage call in the compilation configures.
    /// </summary>
    internal static readonly DiagnosticDescriptor TransactionalOutboxContextNotConfigured = new(
        DiagnosticIds.TransactionalOutboxContextNotConfigured,
        "Transactional outbox context not configured",
        "'{0}' injects ITransactionalOutbox<{1}>, but no UseDbContext<{1}>() call in this compilation configures that context",
        "LiteBus.Outbox",
        DiagnosticSeverity.Warning,
        true,
        description: "The rule runs only when the compilation contains at least one UseDbContext<TContext>() call, because the configuring call may otherwise live in another assembly. Resolving the outbox for an unconfigured context fails on the first enqueue.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>
    ///     Reports two handlers of different messages that share one subscriber name.
    /// </summary>
    internal static readonly DiagnosticDescriptor SubscriberNameReused = new(
        DiagnosticIds.SubscriberNameReused,
        "Subscriber name reused",
        "Subscriber name '{0}' is used by '{1}' and by '{2}'; give each reaction its own name, such as <module>.<event>.<reaction>",
        "LiteBus.Outbox",
        DiagnosticSeverity.Warning,
        true,
        description: "Per-handler outbox rows record the subscriber name. A name shared by reactions to different events makes rows hard to read in operations tooling and makes renaming one handler change the other's recorded identity.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>
    ///     Reports a definition class that implements more than one message definition concern.
    /// </summary>
    internal static readonly DiagnosticDescriptor DefinitionMixesConcerns = new(
        DiagnosticIds.DefinitionMixesConcerns,
        "Definition mixes concerns",
        "Definition '{0}' declares {1}; keep one definition class per concern, such as {2}",
        "LiteBus.Declarations",
        DiagnosticSeverity.Info,
        true,
        description: "Authorization, audit, tenancy and idempotency are unrelated concerns. The registry accepts one class implementing several definitions, but one class per concern keeps each decision readable and reviewable on its own.");

    /// <summary>
    ///     Reports a durable message type without <c>[MessageContract]</c> in an assembly that carries
    ///     <c>[assembly: MessageContractsRegisteredIn]</c>.
    /// </summary>
    internal static readonly DiagnosticDescriptor UnattributedContractInRegisteredAssembly = new(
        DiagnosticIds.UnattributedContractInRegisteredAssembly,
        "Durable message type has no contract attribute",
        "Durable message type '{0}' carries no [MessageContract], but this assembly declares that its contracts are registered in '{1}'; add [MessageContract(\"name\", version)] so the registering assembly is checked against it",
        "LiteBus.Contracts",
        DiagnosticSeverity.Warning,
        true,
        description: "MessageContractsRegisteredIn makes consuming compilations trust the named assembly for every type here, and LB1017 checks only attributed types. An unattributed durable message type would therefore never be checked anywhere. Attributing every durable type keeps the registration verifiable.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>
    ///     Reports a contract registration whose name or version disagrees with the message type's
    ///     <c>[MessageContract]</c>.
    /// </summary>
    internal static readonly DiagnosticDescriptor ContractRegistrationMismatch = new(
        DiagnosticIds.ContractRegistrationMismatch,
        "Contract registration disagrees with [MessageContract]",
        "Contract registration for '{0}' uses name '{1}' version {2}, but its [MessageContract] declares name '{3}' version {4}. Make the registration and the attribute agree.",
        "LiteBus.Contracts",
        DiagnosticSeverity.Warning,
        true,
        description: "When an explicit registration and [MessageContract] disagree, the runtime rejects the registration with MessageContractMismatchException while the host composes, so only a running host finds the mistake. Make the two agree so the mismatch is caught at build time.");

    /// <summary>
    ///     Reports a domain event type with no outbox decision while required decisions are on.
    /// </summary>
    internal static readonly DiagnosticDescriptor UndecidedDomainEvent = new(
        DiagnosticIds.UndecidedDomainEvent,
        "Domain event states no outbox decision",
        "Domain event type '{0}' states no outbox decision while RequireDomainEventDecision is set. Translate it, ignore it, publish it in process, stage it, or subscribe a handler or a projection for it.",
        "LiteBus.Outbox",
        DiagnosticSeverity.Warning,
        true,
        description: "The runtime counterpart is OutboxModuleBuilder.RequireDomainEventDecision, which throws before the commit for a drained event with no decision. A handler or a projection implementation counts as a subscription, the same evidence the subscribed staging rule relies on.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>
    ///     Reports a keyed idempotency declaration for a result-producing command that does not set <c>ReplayResult = true</c>.
    /// </summary>
    internal static readonly DiagnosticDescriptor MissingIdempotencyReplayResult = new(
        DiagnosticIds.MissingIdempotencyReplayResult,
        "Keyed idempotency declaration for result command omits ReplayResult",
        "Idempotency declaration for result command '{0}' does not set ReplayResult = true. Repeats will throw PipelineContractException unless ReplayResult is set to true or a custom IMessageShortcut<{0}, {1}> handles repeats.",
        "LiteBus.Handlers",
        DiagnosticSeverity.Warning,
        true,
        description: "KeyedIdempotencyDeclaration.ReplayResult defaults to false, so a result-producing command stores no payload on its first run and throws PipelineContractException when a duplicate arrives. Set ReplayResult = true on the declaration, or register a custom typed shortcut for the command.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>
    ///     Reports a handler that injects <c>IMessageContext&lt;TContext&gt;</c> without a matching context loader in
    ///     the compilation.
    /// </summary>
    internal static readonly DiagnosticDescriptor MissingContextLoader = new(
        DiagnosticIds.MissingContextLoader,
        "Missing context loader",
        "Handler '{0}' injects IMessageContext<{1}> for message '{2}', but no matching IMessageContextLoader<{2}, {1}> (or base-type or marker-interface loader) exists in this compilation",
        "LiteBus.Handlers",
        DiagnosticSeverity.Warning,
        true,
        description: "Every IMessageContext<TContext> injected by a handler requires a matching IMessageContextLoader<TMessage, TContext> (or axis variant) covering that message type through direct, base-type, or marker-interface assignment.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>
    ///     Reports a handler requesting <c>IMessageContext&lt;TContext&gt;</c> when multiple context loaders match the
    ///     same <c>(TMessage, TContext)</c> pair.
    /// </summary>
    internal static readonly DiagnosticDescriptor DuplicateContextLoader = new(
        DiagnosticIds.DuplicateContextLoader,
        "Duplicate context loader",
        "Multiple context loaders ('{0}' and '{1}') match ({2}, {3}) requested by handler '{4}'. Keep exactly one loader per (TMessage, TContext) pair.",
        "LiteBus.Handlers",
        DiagnosticSeverity.Warning,
        true,
        description: "Multiple context loaders matching the same (TMessage, TContext) pair conflict at composition or runtime. Keep one loader per (TMessage, TContext) pair.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>
    ///     Reports code inside a handler or application service that resolves a LiteBus mediator from
    ///     <c>IServiceProvider</c> instead of constructor injection.
    /// </summary>
    internal static readonly DiagnosticDescriptor ServiceLocatorMediatorResolution = new(
        DiagnosticIds.ServiceLocatorMediatorResolution,
        "Avoid service locator resolution of LiteBus mediators",
        "'{0}' resolves '{1}' through IServiceProvider.{2}. Inject '{1}' through the constructor instead.",
        "LiteBus.Handlers",
        DiagnosticSeverity.Warning,
        true,
        description: "Resolving ICommandMediator, IQueryMediator, IEventMediator, or IMessageMediator from IServiceProvider hides dependencies and bypasses static composition checks. Inject the mediator through the constructor instead.");

    /// <summary>
    ///     Reports a non-command message handler that dispatches more than one independent command commit boundary
    ///     along one execution path.
    /// </summary>
    internal static readonly DiagnosticDescriptor MultipleCommandsInMessageHandler = new(
        DiagnosticIds.MultipleCommandsInMessageHandler,
        "Avoid dispatching multiple commands in one message handler",
        "Message handler '{0}' dispatches more than one command through '{1}'. Each command commits independently; use ICommandBatchMediator for one atomic commit or coordinate separate commits through the outbox or a saga.",
        "LiteBus.Handlers",
        DiagnosticSeverity.Warning,
        true,
        description: "A boundary or adapter message handler has no unit of work of its own. Dispatching more than one independent command or dispatching a command inside a loop commits each command separately, leaving partial writes if a later command fails. Set litebus_forbid_multiple_commands_per_scope = true in .editorconfig alongside CommandModuleBuilder.ForbidMultipleCommandsPerScope().");
}
