namespace LiteBus.Analyzers;

/// <summary>
///     Diagnostic rule identifiers emitted by LiteBus analyzers.
/// </summary>
internal static class DiagnosticIds
{
    /// <summary>
    ///     Duplicate command handler for the same command type.
    /// </summary>
    internal const string DuplicateCommandHandler = "LB1001";

    /// <summary>
    ///     Query handler depends on side-effecting mediators or durable writers.
    /// </summary>
    internal const string QueryHandlerImpurity = "LB1003";

    /// <summary>
    ///     Command with a result type is stored through the inbox API.
    /// </summary>
    internal const string CommandWithResultScheduledToInbox = "LB1004";

    /// <summary>
    ///     Open generic handler type has an unsupported shape.
    /// </summary>
    internal const string UnsupportedOpenGenericHandler = "LB1005";

    /// <summary>
    ///     Message type lacks a durable contract registration.
    /// </summary>
    internal const string MissingMessageContractRegistration = "LB1007";

    /// <summary>
    ///     Command type has no main command handler in the compilation.
    /// </summary>
    internal const string MissingCommandHandler = "LB1008";

    /// <summary>
    ///     Query type has no main query handler in the compilation.
    /// </summary>
    internal const string MissingQueryHandler = "LB1009";

    /// <summary>
    ///     Duplicate query handler for the same query type.
    /// </summary>
    internal const string DuplicateQueryHandler = "LB1010";

    /// <summary>
    ///     Handler tag is not referenced by any publish or send filter in the compilation.
    /// </summary>
    internal const string OrphanHandlerTag = "LB1011";

    /// <summary>
    ///     Handler type name is duplicated across assemblies and may be registered twice.
    /// </summary>
    internal const string DuplicateHandlerAcrossAssemblies = "LB1012";

    /// <summary>
    ///     Type depends on transactional outbox storage without a database context in the same constructor.
    /// </summary>
    internal const string TransactionalOutboxWithoutDbContext = "LB1013";

    /// <summary>
    ///     Inbox or outbox processor is enabled without a dispatcher registration.
    /// </summary>
    internal const string ProcessorEnabledWithoutDispatcher = "LB1014";

    /// <summary>
    ///     Transactional EF storage setup omits the save-changes interceptor.
    /// </summary>
    internal const string TransactionalStorageWithoutInterceptor = "LB1015";

    /// <summary>
    ///     Type depends on transactional inbox storage without a database context in the same constructor.
    /// </summary>
    internal const string TransactionalInboxWithoutDbContext = "LB1016";

    /// <summary>
    ///     Message type declares <c>[MessageContract]</c> but lacks explicit contract registration.
    /// </summary>
    internal const string ExplicitMessageContractRegistration = "LB1017";

    /// <summary>
    ///     Command or query type states no audit position.
    /// </summary>
    internal const string MissingAuditDeclaration = "LB1018";

    /// <summary>
    ///     Shortcut uses the untyped shortcut contract for a message that produces a result.
    /// </summary>
    internal const string UntypedShortcutOnResultMessage = "LB1019";

    /// <summary>
    ///     A message states no position on a metadata value type the project requires it to declare.
    /// </summary>
    internal const string MissingDeclaration = "LB1020";

    /// <summary>
    ///     A required declaration type named in configuration cannot be resolved in the compilation.
    /// </summary>
    internal const string UnresolvedRequiredDeclaration = "LB1021";

    /// <summary>
    ///     A handler priority falls inside the range LiteBus reserves for the handlers it ships.
    /// </summary>
    internal const string ReservedHandlerPriority = "LB1022";

    /// <summary>
    ///     A command handler sends or publishes another message through a mediator inside its handle method.
    /// </summary>
    internal const string NestedMediationInCommandHandler = "LB1023";

    /// <summary>
    ///     A command handler injects an external side-effect type through its constructor.
    /// </summary>
    internal const string ExternalSideEffectInCommandHandler = "LB1024";

    /// <summary>
    ///     A command handler injects the non-transactional outbox while the compilation configures the transactional one.
    /// </summary>
    internal const string NonTransactionalOutboxInCommandHandler = "LB1025";

    /// <summary>
    ///     A type injects a transactional outbox for a context no outbox storage call in the compilation configures.
    /// </summary>
    internal const string TransactionalOutboxContextNotConfigured = "LB1026";

    /// <summary>
    ///     Two handlers of different messages share one subscriber name.
    /// </summary>
    internal const string SubscriberNameReused = "LB1027";

    /// <summary>
    ///     One definition class declares more than one metadata concern.
    /// </summary>
    internal const string DefinitionMixesConcerns = "LB1028";

    /// <summary>
    ///     A durable message type in an assembly that declares where its contracts are registered carries no
    ///     <c>[MessageContract]</c> attribute.
    /// </summary>
    internal const string UnattributedContractInRegisteredAssembly = "LB1029";

    /// <summary>
    ///     A contract registration's name or version disagrees with the message type's <c>[MessageContract]</c>.
    /// </summary>
    internal const string ContractRegistrationMismatch = "LB1030";

    /// <summary>
    ///     A domain event type states no outbox decision while required decisions are on.
    /// </summary>
    internal const string UndecidedDomainEvent = "LB1031";

    /// <summary>
    ///     A keyed idempotency declaration for a result-producing command does not set <c>ReplayResult = true</c>.
    /// </summary>
    internal const string MissingIdempotencyReplayResult = "LB1032";

    /// <summary>
    ///     A handler injects <c>IMessageContext&lt;TContext&gt;</c> without a matching context loader in the compilation.
    /// </summary>
    internal const string MissingContextLoader = "LB1033";

    /// <summary>
    ///     Multiple context loaders in the compilation match the same <c>(TMessage, TContext)</c> pair requested by a
    ///     handler.
    /// </summary>
    internal const string DuplicateContextLoader = "LB1034";

    /// <summary>
    ///     Handler or application service code resolves a LiteBus mediator from <c>IServiceProvider</c> instead of
    ///     constructor injection.
    /// </summary>
    internal const string ServiceLocatorMediatorResolution = "LB1035";

    /// <summary>
    ///     A non-command message handler dispatches more than one independent command commit boundary in one
    ///     execution path.
    /// </summary>
    internal const string MultipleCommandsInMessageHandler = "LB1036";
}
